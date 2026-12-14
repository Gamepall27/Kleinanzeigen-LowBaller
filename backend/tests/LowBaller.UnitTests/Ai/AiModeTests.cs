using System.Net;
using LowBaller.Application.Abstractions;
using LowBaller.Infrastructure;
using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Ai.Runtime;
using LowBaller.Infrastructure.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Ai;

public sealed class AiModeTests : IDisposable
{
    private const string Key = "sk-ant-test-0123456789abcdef";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lowballer-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private (ServiceProvider Services, UserSettingsStore Store) Build(Dictionary<string, string?> settings)
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection(settings);
        var store = builder.AddLowBallerUserSettings(_directory);
        var configuration = builder.Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLowBallerInfrastructure(configuration);
        return (services.BuildServiceProvider(), store);
    }

    private static IMarketDataProvider WebResearch(IServiceProvider services) =>
        services.GetServices<IMarketDataProvider>().OfType<AnthropicWebResearchMarketDataProvider>().Single();

    [Fact]
    public void Auto_prefers_the_local_model_like_before()
    {
        var (services, _) = Build(new() { ["OLLAMA_URL"] = "http://127.0.0.1:11434", ["ANTHROPIC_API_KEY"] = Key });
        var status = services.GetRequiredService<AiStatusService>();

        Assert.Equal(AiMode.Auto, status.Mode);
        Assert.Equal(AiMode.Local, status.ActiveBackend);
    }

    [Fact]
    public void Local_mode_uses_ollama_on_this_machine_and_switches_claude_off()
    {
        var (services, _) = Build(new() { ["Ai:Mode"] = "Local", ["ANTHROPIC_API_KEY"] = Key });

        var recognition = services.GetRequiredService<IProductExtractionAiProvider>();
        Assert.StartsWith("Ollama", recognition.Name, StringComparison.Ordinal);
        Assert.Equal(OllamaOptions.DefaultBaseUrl, services.GetRequiredService<IOptions<OllamaOptions>>().Value.BaseUrl);
        Assert.False(WebResearch(services).IsEnabled);
        Assert.True(services.GetRequiredService<IComponentScoreEstimator>().IsEnabled);
    }

    [Fact]
    public void Anthropic_mode_uses_claude_with_web_research_and_leaves_ollama_alone()
    {
        var (services, _) = Build(new() { ["Ai:Mode"] = "Anthropic", ["OLLAMA_URL"] = "http://127.0.0.1:11434", ["ANTHROPIC_API_KEY"] = Key });

        Assert.Equal("Claude", services.GetRequiredService<IProductExtractionAiProvider>().Name);
        Assert.True(WebResearch(services).IsEnabled);
        Assert.False(services.GetRequiredService<IComponentScoreEstimator>().IsEnabled);
    }

    [Fact]
    public void Mode_and_key_can_be_switched_while_running()
    {
        var (services, store) = Build(new() { ["OLLAMA_URL"] = "http://127.0.0.1:11434" });
        var recognition = services.GetRequiredService<IProductExtractionAiProvider>();
        var status = services.GetRequiredService<AiStatusService>();
        Assert.StartsWith("Ollama", recognition.Name, StringComparison.Ordinal);
        Assert.False(status.GetStatus().AnthropicKeyConfigured);

        store.Update(new Dictionary<string, string?> { ["Ai:Mode"] = "Anthropic", ["Ai:Anthropic:ApiKey"] = Key });

        Assert.Equal("Claude", recognition.Name);
        Assert.True(recognition.IsEnabled);
        Assert.True(WebResearch(services).IsEnabled);
        var snapshot = status.GetStatus();
        Assert.Equal(AiMode.Anthropic, snapshot.ActiveBackend);
        Assert.Equal("cdef", snapshot.AnthropicKeyHint);

        store.Update(new Dictionary<string, string?> { ["Ai:Anthropic:ApiKey"] = null });
        Assert.False(recognition.IsEnabled);
        Assert.Equal(AiRuntimeState.NotConfigured, status.GetStatus().Runtime.State);
    }

    [Fact]
    public void Switching_to_local_mode_at_runtime_uses_ollama_on_this_machine()
    {
        var (services, store) = Build(new() { ["ANTHROPIC_API_KEY"] = Key });
        var recognition = services.GetRequiredService<IProductExtractionAiProvider>();
        var estimator = services.GetRequiredService<IComponentScoreEstimator>();
        Assert.Equal("Claude", recognition.Name);
        Assert.False(estimator.IsEnabled);

        store.Update(new Dictionary<string, string?> { ["Ai:Mode"] = "Local" });

        Assert.StartsWith("Ollama", recognition.Name, StringComparison.Ordinal);
        Assert.True(recognition.IsEnabled);
        Assert.True(estimator.IsEnabled);
        Assert.Equal(AiMode.Local, services.GetRequiredService<AiStatusService>().ActiveBackend);
    }

    [Fact]
    public void Auto_falls_back_to_claude_when_ollama_must_not_recognise_products()
    {
        var (services, _) = Build(new()
        {
            ["OLLAMA_URL"] = "http://127.0.0.1:11434",
            ["Ai:Ollama:EnableProductRecognition"] = "false",
            ["ANTHROPIC_API_KEY"] = Key,
        });

        var recognition = services.GetRequiredService<IProductExtractionAiProvider>();
        Assert.Equal("Claude", recognition.Name);
        Assert.True(recognition.IsEnabled);
        // Ollama still estimates component scores, as before.
        Assert.True(services.GetRequiredService<IComponentScoreEstimator>().IsEnabled);
    }

    [Fact]
    public void Without_any_ai_the_status_says_so()
    {
        var (services, _) = Build([]);

        var snapshot = services.GetRequiredService<AiStatusService>().GetStatus();

        Assert.Null(snapshot.ActiveBackend);
        Assert.Equal(AiRuntimeState.NotConfigured, snapshot.Runtime.State);
        Assert.False(snapshot.LocalAiAvailable);
    }
}

public sealed class AnthropicConnectionCheckTests
{
    private static AnthropicConnectionCheck Create(HttpStatusCode answer, string? key = "sk-ant-test-0123456789abcdef")
    {
        var gateway = new AnthropicGateway(new StaticOptionsMonitor<AnthropicOptions>(new AnthropicOptions { ApiKey = key }));
        return new AnthropicConnectionCheck(gateway, new FactoryFor(new StatusHandler(answer)), NullLogger<AnthropicConnectionCheck>.Instance)
        {
            ModelsEndpoint = new Uri("https://anthropic.test/v1/models?limit=1"),
        };
    }

    [Fact]
    public async Task A_working_key_is_ready()
    {
        var check = Create(HttpStatusCode.OK);
        Assert.Equal(AiRuntimeState.Idle, check.Status.State);

        await check.StartCheck();

        Assert.Equal(AiRuntimeState.Ready, check.Status.State);
    }

    [Fact]
    public async Task A_rejected_key_is_reported()
    {
        var check = Create(HttpStatusCode.Unauthorized);

        await check.StartCheck();

        Assert.Equal(AiRuntimeState.Error, check.Status.State);
        Assert.Contains("ungültig", check.Status.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_key_nothing_is_checked()
    {
        var check = Create(HttpStatusCode.OK, key: null);

        Assert.True(check.StartCheck().IsCompleted);
        Assert.Equal(AiRuntimeState.NotConfigured, check.Status.State);
    }

    private sealed class StatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("2023-06-01", request.Headers.GetValues("anthropic-version").Single());
            Assert.True(request.Headers.Contains("x-api-key"));
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
