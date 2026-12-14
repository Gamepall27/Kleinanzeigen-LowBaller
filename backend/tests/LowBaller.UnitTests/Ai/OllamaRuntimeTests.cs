using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Ai.Runtime;
using LowBaller.UnitTests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Ai;

public sealed class OllamaRuntimeTests : IDisposable
{
    private readonly string _executable = Path.GetTempFileName();
    private readonly FixedTimeProvider _time = new(TestData.Now);
    private readonly FakeOllama _ollama = new();

    public void Dispose() => File.Delete(_executable);

    private OllamaRuntime Create(OllamaOptions options, IOllamaProcessLauncher? launcher = null) =>
        new(new FactoryFor(_ollama), Options.Create(options), launcher ?? new FakeLauncher(_ollama), _time, NullLogger<OllamaRuntime>.Instance);

    private OllamaOptions LocalOptions(string? executable = null) => new()
    {
        BaseUrl = OllamaOptions.DefaultBaseUrl,
        Model = "qwen3.5:4b",
        ExecutablePath = executable,
        StartupTimeout = TimeSpan.FromSeconds(5),
        KeepAlive = "30m",
    };

    [Fact]
    public async Task Uses_an_ollama_that_is_already_running_and_loads_the_model()
    {
        _ollama.Running = true;
        _ollama.Models.Add("qwen3.5:4b");
        var launcher = new FakeLauncher(_ollama);
        using var runtime = Create(LocalOptions(_executable), launcher);

        Assert.Equal(AiRuntimeState.Idle, runtime.Status.State);
        await runtime.EnsureReadyAsync(CancellationToken.None);

        Assert.Equal(AiRuntimeState.Ready, runtime.Status.State);
        Assert.Equal(0, launcher.Starts);
        Assert.False(runtime.OwnsProcess);
        Assert.Contains("POST /api/generate", _ollama.Calls);
    }

    [Fact]
    public async Task Starts_the_bundled_ollama_when_nothing_answers_and_stops_it_when_idle()
    {
        _ollama.Models.Add("qwen3.5:4b");
        var launcher = new FakeLauncher(_ollama);
        var options = LocalOptions(_executable);
        options.ModelsDirectory = "/data/models";
        using var runtime = Create(options, launcher);

        await runtime.EnsureReadyAsync(CancellationToken.None);

        Assert.Equal(1, launcher.Starts);
        Assert.Equal("127.0.0.1:11434", launcher.Environment!["OLLAMA_HOST"]);
        Assert.Equal("/data/models", launcher.Environment["OLLAMA_MODELS"]);
        Assert.True(runtime.OwnsProcess);

        // Within the idle time nothing happens.
        _time.Now += TimeSpan.FromMinutes(10);
        runtime.CheckIdle();
        Assert.True(runtime.OwnsProcess);

        _time.Now += TimeSpan.FromMinutes(25);
        Assert.Equal(AiRuntimeState.Idle, runtime.Status.State);
        runtime.CheckIdle();
        Assert.False(runtime.OwnsProcess);
        Assert.True(launcher.Last!.Stopped);

        // The next check starts it again.
        await runtime.EnsureReadyAsync(CancellationToken.None);
        Assert.Equal(2, launcher.Starts);
    }

    [Fact]
    public async Task Use_keeps_the_model_from_being_stopped()
    {
        _ollama.Models.Add("qwen3.5:4b");
        using var runtime = Create(LocalOptions(_executable));
        await runtime.EnsureReadyAsync(CancellationToken.None);

        _time.Now += TimeSpan.FromMinutes(20);
        runtime.Touch();
        _time.Now += TimeSpan.FromMinutes(20);
        runtime.CheckIdle();

        Assert.True(runtime.OwnsProcess);
        Assert.Equal(AiRuntimeState.Ready, runtime.Status.State);
    }

    [Fact]
    public async Task Downloads_a_missing_model_on_this_machine()
    {
        _ollama.Running = true;
        using var runtime = Create(LocalOptions());

        await runtime.EnsureReadyAsync(CancellationToken.None);

        Assert.Contains("POST /api/pull", _ollama.Calls);
        Assert.Equal(AiRuntimeState.Ready, runtime.Status.State);
    }

    [Fact]
    public async Task Never_downloads_onto_a_remote_ollama()
    {
        _ollama.Running = true;
        var options = LocalOptions();
        options.BaseUrl = new Uri("https://gaming-pc.example.ts.net/");
        using var runtime = Create(options);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.EnsureReadyAsync(CancellationToken.None));

        Assert.Contains("fehlt auf dem Ollama-Server", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("POST /api/pull", _ollama.Calls);
    }

    [Fact]
    public async Task Reports_a_clear_error_when_ollama_is_not_running_and_cannot_be_started()
    {
        using var runtime = Create(LocalOptions());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.EnsureReadyAsync(CancellationToken.None));

        Assert.Contains("Ollama antwortet nicht", error.Message, StringComparison.Ordinal);
        Assert.Equal(AiRuntimeState.Error, runtime.Status.State);
    }

    [Fact]
    public async Task Reports_missing_installation_when_the_executable_is_gone()
    {
        using var runtime = Create(LocalOptions(Path.Combine(Path.GetTempPath(), "does-not-exist", "ollama.exe")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.EnsureReadyAsync(CancellationToken.None));

        Assert.Equal(AiRuntimeState.NotConfigured, runtime.Status.State);
        Assert.Contains("Setup", runtime.Status.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_when_the_started_process_exits_at_once()
    {
        using var runtime = Create(LocalOptions(_executable), new FakeLauncher(_ollama, startsServer: false));

        await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.EnsureReadyAsync(CancellationToken.None));

        Assert.Contains("direkt nach dem Start beendet", runtime.Status.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_load_errors_of_the_model()
    {
        _ollama.Running = true;
        _ollama.Models.Add("qwen3.5:4b");
        _ollama.GenerateStatus = System.Net.HttpStatusCode.InternalServerError;
        using var runtime = Create(LocalOptions());

        await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.EnsureReadyAsync(CancellationToken.None));

        Assert.Contains("out of memory", runtime.Status.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Is_not_configured_without_address()
    {
        using var runtime = Create(new OllamaOptions());

        Assert.Equal(AiRuntimeState.NotConfigured, runtime.Status.State);
        Assert.True(runtime.StartWarmup().IsCompleted);
    }

    [Theory]
    [InlineData("30m", 30 * 60)]
    [InlineData("1h", 3600)]
    [InlineData("90s", 90)]
    [InlineData("300", 300)]
    [InlineData("kaputt", 300)]
    public void Parses_keep_alive(string value, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), OllamaOptions.ParseKeepAlive(value));
}
