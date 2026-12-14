using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Ai.Runtime;

/// <summary>
/// Brings the local model up on demand: checks whether Ollama answers, starts the bundled <c>ollama serve</c> if not,
/// downloads the model when it is missing and loads it into memory. The status (starting, loading, ready) is shown in
/// the extension while the first check of a session waits. An Ollama started here is stopped again after the idle
/// time; an Ollama that was already running (installed by the user) is used as it is and never stopped.
/// </summary>
public sealed class OllamaRuntime : IDisposable
{
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IdleCheckInterval = TimeSpan.FromMinutes(1);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OllamaOptions _options;
    private readonly IOllamaProcessLauncher _launcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OllamaRuntime> _logger;
    private readonly Lock _lock = new();
    private readonly ITimer? _idleTimer;
    private AiRuntimeStatus _status = new(AiRuntimeState.Idle);
    private Task? _warmup;
    private IOllamaProcess? _process;
    private DateTimeOffset _lastUsed;

    public OllamaRuntime(
        IHttpClientFactory httpClientFactory,
        IOptions<OllamaOptions> options,
        IOllamaProcessLauncher launcher,
        TimeProvider timeProvider,
        ILogger<OllamaRuntime> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _launcher = launcher;
        _timeProvider = timeProvider;
        _logger = logger;
        if (_options.CanStartProcess)
        {
            _idleTimer = timeProvider.CreateTimer(_ => CheckIdle(), null, IdleCheckInterval, IdleCheckInterval);
        }
    }

    public bool IsConfigured => _options.IsConfigured;

    /// <summary>Set up on purpose (address, or Ollama that LowBaller starts), not just Ollama's default address.</summary>
    public bool IsExplicitlyConfigured => _options.IsConfigured && !_options.UsesImplicitBaseUrl;

    public bool RecognitionEnabled => _options.EnableProductRecognition;

    public string ModelName => _options.Model;

    /// <summary>True while an Ollama started by LowBaller is running.</summary>
    public bool OwnsProcess
    {
        get
        {
            lock (_lock)
            {
                return _process is { HasExited: false };
            }
        }
    }

    public AiRuntimeStatus Status
    {
        get
        {
            if (!_options.IsConfigured)
            {
                return new AiRuntimeStatus(AiRuntimeState.NotConfigured, Message: "Die lokale KI ist auf diesem Server nicht eingerichtet.");
            }

            lock (_lock)
            {
                if (_status.State == AiRuntimeState.Ready && !IsFresh())
                {
                    return new AiRuntimeStatus(AiRuntimeState.Idle, Message: "Das KI-Modell ist entladen und wird beim nächsten Check wieder geladen.");
                }

                return _status;
            }
        }
    }

    /// <summary>Starts bringing the model up in the background (no-op while it runs or when it is ready).</summary>
    public Task StartWarmup()
    {
        if (!_options.IsConfigured)
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            if (_warmup is { IsCompleted: false })
            {
                return _warmup;
            }

            if (_status.State == AiRuntimeState.Ready && IsFresh())
            {
                return Task.CompletedTask;
            }

            _status = new AiRuntimeStatus(AiRuntimeState.Starting, Message: "Die KI fährt hoch …");
            _warmup = Task.Run(RunWarmupAsync);
            return _warmup;
        }
    }

    /// <summary>Waits until the model is ready; throws with a user-readable message when it cannot be brought up.</summary>
    public async Task EnsureReadyAsync(CancellationToken cancellationToken)
    {
        await StartWarmup().WaitAsync(cancellationToken).ConfigureAwait(false);
        var status = Status;
        if (status.State != AiRuntimeState.Ready)
        {
            throw new InvalidOperationException(status.Message ?? "Die lokale KI ist nicht bereit.");
        }

        Touch();
    }

    /// <summary>Marks the model as used now (keeps it from being counted as unloaded or stopped).</summary>
    public void Touch()
    {
        lock (_lock)
        {
            _lastUsed = _timeProvider.GetUtcNow();
        }
    }

    /// <summary>Stops an Ollama started here once it has been idle for longer than the idle time.</summary>
    internal void CheckIdle()
    {
        IOllamaProcess? stop = null;
        lock (_lock)
        {
            if (_process is null || _warmup is { IsCompleted: false })
            {
                return;
            }

            if (_process.HasExited)
            {
                stop = _process;
                _process = null;
                _status = new AiRuntimeStatus(AiRuntimeState.Idle);
            }
            else if (_timeProvider.GetUtcNow() - _lastUsed > _options.EffectiveIdleShutdown)
            {
                stop = _process;
                _process = null;
                _status = new AiRuntimeStatus(AiRuntimeState.Idle, Message: "Die lokale KI wurde nach längerer Pause beendet und startet beim nächsten Check neu.");
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Stopping the local Ollama after {Idle} without requests", _options.EffectiveIdleShutdown);
                }
            }
        }

        if (stop is not null)
        {
            StopQuietly(stop);
        }
    }

    public void Dispose()
    {
        _idleTimer?.Dispose();
        IOllamaProcess? process;
        lock (_lock)
        {
            process = _process;
            _process = null;
        }

        if (process is not null)
        {
            StopQuietly(process);
        }
    }

    private bool IsFresh() => _timeProvider.GetUtcNow() - _lastUsed <= OllamaOptions.ParseKeepAlive(_options.KeepAlive);

    private void SetStatus(AiRuntimeState state, int? progress = null, string? message = null)
    {
        lock (_lock)
        {
            _status = new AiRuntimeStatus(state, progress, message);
        }
    }

    private async Task RunWarmupAsync()
    {
        var baseUrl = _options.BaseUrl!;
        try
        {
            var client = _httpClientFactory.CreateClient(OllamaProductExtractionProvider.HttpClientName);
            if (!await PingAsync(client, baseUrl).ConfigureAwait(false) && !await StartProcessAsync(client, baseUrl).ConfigureAwait(false))
            {
                return;
            }

            if (!await HasModelAsync(client, baseUrl).ConfigureAwait(false))
            {
                // Never download gigabytes onto another machine; only onto this one.
                if (!_options.AutoPullModel || !baseUrl.IsLoopback)
                {
                    SetStatus(AiRuntimeState.Error, message: baseUrl.IsLoopback
                        ? $"Das KI-Modell {_options.Model} fehlt. Bitte das Setup erneut ausführen."
                        : $"Das KI-Modell {_options.Model} fehlt auf dem Ollama-Server ({baseUrl.Host}).");
                    return;
                }

                if (!await PullModelAsync(client, baseUrl).ConfigureAwait(false))
                {
                    return;
                }
            }

            SetStatus(AiRuntimeState.LoadingModel, message: "Die KI fährt hoch, das Modell wird geladen …");
            using (var timeout = new CancellationTokenSource(_options.LoadTimeout, _timeProvider))
            {
                // A generate request without prompt only loads the model (Ollama API).
                using var response = await client.PostAsJsonAsync(
                    new Uri(baseUrl, "api/generate"),
                    new { model = _options.Model, keep_alive = _options.KeepAlive, stream = false },
                    timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    SetStatus(AiRuntimeState.Error, message: $"Das KI-Modell konnte nicht geladen werden: {ReadError(body) ?? $"HTTP {(int)response.StatusCode}"}");
                    return;
                }
            }

            lock (_lock)
            {
                _lastUsed = _timeProvider.GetUtcNow();
                _status = new AiRuntimeStatus(AiRuntimeState.Ready);
            }

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Local model {Model} is ready", _options.Model);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Bringing up the local model failed");
            var reason = exception is OperationCanceledException ? "Zeitüberschreitung" : exception.Message;
            SetStatus(AiRuntimeState.Error, message: $"Die lokale KI konnte nicht gestartet werden ({reason}).");
        }
    }

    private async Task<bool> StartProcessAsync(HttpClient client, Uri baseUrl)
    {
        if (!_options.CanStartProcess || !baseUrl.IsLoopback)
        {
            SetStatus(AiRuntimeState.Error, message: $"Ollama antwortet nicht unter {baseUrl.GetLeftPart(UriPartial.Authority)}. Läuft Ollama?");
            return false;
        }

        if (!File.Exists(_options.ExecutablePath))
        {
            SetStatus(AiRuntimeState.NotConfigured, message: "Die lokale KI ist nicht installiert. Bitte das Setup erneut ausführen und \"Lokale KI\" wählen.");
            return false;
        }

        var environment = new Dictionary<string, string>
        {
            ["OLLAMA_HOST"] = $"{baseUrl.Host}:{baseUrl.Port}",
            ["OLLAMA_KEEP_ALIVE"] = _options.KeepAlive,
        };
        if (!string.IsNullOrWhiteSpace(_options.ModelsDirectory))
        {
            environment["OLLAMA_MODELS"] = _options.ModelsDirectory;
        }

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Starting {Executable}", _options.ExecutablePath);
        }
        var process = _launcher.Start(_options.ExecutablePath!, environment);
        lock (_lock)
        {
            _process = process;
            _lastUsed = _timeProvider.GetUtcNow();
        }

        var deadline = _timeProvider.GetUtcNow() + _options.StartupTimeout;
        while (_timeProvider.GetUtcNow() < deadline)
        {
            if (process.HasExited)
            {
                SetStatus(AiRuntimeState.Error, message: "Ollama wurde direkt nach dem Start beendet. Ist der Port schon belegt?");
                return false;
            }

            if (await PingAsync(client, baseUrl).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), _timeProvider).ConfigureAwait(false);
        }

        SetStatus(AiRuntimeState.Error, message: "Ollama ist nicht rechtzeitig gestartet.");
        return false;
    }

    private static async Task<bool> PingAsync(HttpClient client, Uri baseUrl)
    {
        try
        {
            using var timeout = new CancellationTokenSource(PingTimeout);
            using var response = await client.GetAsync(new Uri(baseUrl, "api/version"), timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<bool> HasModelAsync(HttpClient client, Uri baseUrl)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var document = JsonDocument.Parse(await client.GetStringAsync(new Uri(baseUrl, "api/tags"), timeout.Token).ConfigureAwait(false));
        if (!document.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var wanted = _options.Model.Contains(':', StringComparison.Ordinal) ? _options.Model : _options.Model + ":latest";
        return models.EnumerateArray().Any(model =>
            (model.TryGetProperty("name", out var name) && string.Equals(name.GetString(), wanted, StringComparison.OrdinalIgnoreCase))
            || (model.TryGetProperty("model", out var id) && string.Equals(id.GetString(), wanted, StringComparison.OrdinalIgnoreCase)));
    }

    private async Task<bool> PullModelAsync(HttpClient client, Uri baseUrl)
    {
        SetStatus(AiRuntimeState.DownloadingModel, 0, $"Das KI-Modell {_options.Model} wird heruntergeladen (einmalig, mehrere GB) …");
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Pulling model {Model}", _options.Model);
        }
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl, "api/pull"))
        {
            Content = JsonContent.Create(new { model = _options.Model, stream = true }),
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            SetStatus(AiRuntimeState.Error, message: $"Das KI-Modell konnte nicht geladen werden: {ReadError(body) ?? $"HTTP {(int)response.StatusCode}"}");
            return false;
        }

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync().ConfigureAwait(false));
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var update = JsonDocument.Parse(line);
            var root = update.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                SetStatus(AiRuntimeState.Error, message: $"Download des KI-Modells fehlgeschlagen: {error.GetString()}");
                return false;
            }

            if (root.TryGetProperty("total", out var total) && total.TryGetInt64(out var totalBytes) && totalBytes > 0
                && root.TryGetProperty("completed", out var completed) && completed.TryGetInt64(out var completedBytes))
            {
                var percent = (int)Math.Clamp(completedBytes * 100 / totalBytes, 0, 100);
                SetStatus(AiRuntimeState.DownloadingModel, percent, $"Das KI-Modell {_options.Model} wird heruntergeladen (einmalig) …");
            }
        }

        return true;
    }

    private static string? ReadError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void StopQuietly(IOllamaProcess process)
    {
        try
        {
            process.Stop();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _logger.LogWarning(exception, "Stopping Ollama failed");
        }
        finally
        {
            process.Dispose();
        }
    }
}
