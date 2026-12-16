using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LowBaller.IntegrationTests;

public sealed class UpdateEndpointTests : IDisposable
{
    private readonly OfflineApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private HttpClient Client(bool fromThisMachine) => _factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IStartupFilter>(new AiEndpointTests.RemoteAddressFilter(fromThisMachine ? IPAddress.Loopback : IPAddress.Parse("100.64.0.7")))))
        .CreateClient();

    [Fact]
    public async Task Outside_the_windows_service_updates_are_off_and_github_is_not_asked()
    {
        var response = await Client(fromThisMachine: true).PostAsync("/api/v1/updates/check", null);
        response.EnsureSuccessStatusCode();
        using var status = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal("Disabled", status.RootElement.GetProperty("state").GetString());
        Assert.False(status.RootElement.GetProperty("canInstall").GetBoolean());
        Assert.True(status.RootElement.GetProperty("autoInstall").GetBoolean());
        Assert.True(status.RootElement.GetProperty("canChangeSettings").GetBoolean());
    }

    [Fact]
    public async Task Automatic_updates_can_be_turned_off_only_from_this_machine()
    {
        var remote = await Client(fromThisMachine: false).PutAsJsonAsync("/api/v1/updates/settings", new { autoInstall = false });
        Assert.Equal(HttpStatusCode.Forbidden, remote.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(fromThisMachine: false).PostAsync("/api/v1/updates/install", null)).StatusCode);

        var client = Client(fromThisMachine: true);
        (await client.PutAsJsonAsync("/api/v1/updates/settings", new { autoInstall = false })).EnsureSuccessStatusCode();
        using var status = JsonDocument.Parse(await client.GetStringAsync("/api/v1/updates/status"));
        Assert.False(status.RootElement.GetProperty("autoInstall").GetBoolean());
        Assert.Contains("\"AutoInstall\": \"false\"", File.ReadAllText(Path.Combine(_factory.DataDirectory, "settings.json")), StringComparison.Ordinal);
    }
}
