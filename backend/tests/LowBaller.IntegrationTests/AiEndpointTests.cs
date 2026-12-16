using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LowBaller.Api;
using LowBaller.Infrastructure.Ai.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LowBaller.IntegrationTests;

public sealed class AiEndpointTests : IDisposable
{
    private const string Key = "sk-ant-test-0123456789abcdef";
    private readonly OfflineApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    /// <summary>
    /// TestServer has no client address; this sets one (loopback = the extension on the same PC). The Anthropic key
    /// check is answered by a stand-in, nothing goes to the internet.
    /// </summary>
    private HttpClient Client(bool fromThisMachine, HttpStatusCode anthropicAnswer = HttpStatusCode.Unauthorized) => _factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStartupFilter>(new RemoteAddressFilter(fromThisMachine ? IPAddress.Loopback : IPAddress.Parse("100.64.0.7")));
            services.AddHttpClient(AnthropicConnectionCheck.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new StatusHandler(anthropicAnswer));
        }))
        .CreateClient();

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task Status_without_any_ai_says_not_configured()
    {
        var status = await Json(await Client(fromThisMachine: true).GetAsync("/api/v1/ai/status"));

        Assert.Equal("Auto", status.GetProperty("mode").GetString());
        Assert.Equal("NotConfigured", status.GetProperty("state").GetString());
        Assert.False(status.GetProperty("localAiAvailable").GetBoolean());
        Assert.True(status.GetProperty("canChangeSettings").GetBoolean());
    }

    [Fact]
    public async Task Switching_to_anthropic_stores_the_key_and_checks_it()
    {
        var client = Client(fromThisMachine: true, HttpStatusCode.Unauthorized);

        var response = await client.PutAsJsonAsync("/api/v1/ai/settings", new { mode = "Anthropic", anthropicApiKey = Key });
        response.EnsureSuccessStatusCode();
        var status = await Json(response);
        Assert.Equal("Anthropic", status.GetProperty("mode").GetString());
        Assert.Equal("cdef", status.GetProperty("anthropicKeyHint").GetString());
        Assert.DoesNotContain(Key, status.GetRawText(), StringComparison.Ordinal);

        // The key check runs in the background; the stand-in rejects the key.
        JsonElement current = default;
        for (var i = 0; i < 50; i++)
        {
            current = await Json(await client.GetAsync("/api/v1/ai/status"));
            if (current.GetProperty("state").GetString() == "Error")
            {
                break;
            }

            await Task.Delay(50);
        }

        Assert.Equal("Error", current.GetProperty("state").GetString());
        Assert.Contains("ungültig", current.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_factory.DataDirectory, "settings.json")));
    }

    [Fact]
    public async Task Warmup_with_a_working_key_reports_ready()
    {
        var client = Client(fromThisMachine: true, HttpStatusCode.OK);
        (await client.PutAsJsonAsync("/api/v1/ai/settings", new { mode = "Anthropic", anthropicApiKey = Key })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync("/api/v1/ai/warmup", null)).StatusCode);
        string? state = null;
        for (var i = 0; i < 50 && state != "Ready"; i++)
        {
            state = (await Json(await client.GetAsync("/api/v1/ai/status"))).GetProperty("state").GetString();
            await Task.Delay(50);
        }

        Assert.Equal("Ready", state);
    }

    [Fact]
    public async Task Settings_cannot_be_changed_from_another_machine()
    {
        var client = Client(fromThisMachine: false);

        var response = await client.PutAsJsonAsync("/api/v1/ai/settings", new { mode = "Anthropic", anthropicApiKey = Key });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var status = await Json(await client.GetAsync("/api/v1/ai/status"));
        Assert.False(status.GetProperty("canChangeSettings").GetBoolean());
        Assert.False(File.Exists(Path.Combine(_factory.DataDirectory, "settings.json")));
    }

    [Theory]
    [InlineData("X-Forwarded-For", "100.64.0.7")]
    [InlineData("Tailscale-User-Login", "someone@example.com")]
    [InlineData("Origin", "https://www.kleinanzeigen.de")]
    public async Task Settings_cannot_be_changed_through_a_proxy_or_from_a_web_page(string header, string value)
    {
        var client = Client(fromThisMachine: true);
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/ai/settings") { Content = JsonContent.Create(new { mode = "Local" }) };
        request.Headers.TryAddWithoutValidation(header, value);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task The_extension_may_change_settings()
    {
        var client = Client(fromThisMachine: true);
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/ai/settings") { Content = JsonContent.Create(new { mode = "Local" }) };
        request.Headers.TryAddWithoutValidation("Origin", "chrome-extension://abcdefghijklmnopabcdefghijklmnop");

        var response = await client.SendAsync(request);

        response.EnsureSuccessStatusCode();
        Assert.Equal("Local", (await Json(response)).GetProperty("mode").GetString());
    }

    [Theory]
    [InlineData("""{ "anthropicApiKey": "zu kurz" }""")]
    [InlineData("""{ "mode": "Irgendwas" }""")]
    public async Task Invalid_settings_are_rejected(string body)
    {
        var client = Client(fromThisMachine: true);

        var response = await client.PutAsync("/api/v1/ai/settings", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    internal sealed class RemoteAddressFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class StatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }
}

public sealed class LocalRequestTests
{
    private static DefaultHttpContext Context(string address, params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        foreach (var (name, value) in headers)
        {
            context.Request.Headers[name] = value;
        }

        return context;
    }

    [Fact]
    public void Loopback_without_proxy_headers_is_local() => Assert.True(LocalRequest.IsLocal(Context("127.0.0.1")));

    [Fact]
    public void Ipv6_loopback_is_local() => Assert.True(LocalRequest.IsLocal(Context("::1")));

    [Fact]
    public void Tailnet_address_is_not_local() => Assert.False(LocalRequest.IsLocal(Context("100.101.102.103")));

    [Fact]
    public void Forwarded_by_tailscale_serve_is_not_local() =>
        Assert.False(LocalRequest.IsLocal(Context("127.0.0.1", ("Tailscale-User-Name", "Joshua"))));

    [Fact]
    public void Edge_extension_origin_is_local() =>
        Assert.True(LocalRequest.IsLocal(Context("127.0.0.1", ("Origin", "chrome-extension://abc"))));
}
