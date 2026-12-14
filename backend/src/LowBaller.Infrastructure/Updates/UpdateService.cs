using System.Diagnostics;
using System.Text.Json;
using LowBaller.Infrastructure.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Updates;

public enum UpdateState
{
    /// <summary>Not the Windows installation (Docker, development): no updates.</summary>
    Disabled,
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Installing,
    Error,
}

/// <param name="Progress">Download progress in percent.</param>
/// <param name="Message">German text for the popup.</param>
public sealed record UpdateStatus(
    UpdateState State,
    string CurrentVersion,
    string? LatestVersion,
    Uri? ReleaseUrl,
    bool AutoInstall,
    bool CanInstall,
    DateTimeOffset? LastChecked,
    int? Progress,
    string? Message);

/// <summary>Starts the downloaded setup. Replaced in tests.</summary>
public interface ISetupLauncher
{
    void Launch(string setupPath, string logPath);
}

/// <summary>
/// Runs the Inno setup silently in update mode: it keeps the chosen way and the settings, stops this service,
/// replaces the files and starts the service again. The setup is not a child that dies with the service.
/// </summary>
public sealed class ProcessSetupLauncher : ISetupLauncher
{
    public void Launch(string setupPath, string logPath)
    {
        var start = new ProcessStartInfo(setupPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(setupPath)!,
        };
        foreach (var argument in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/UPDATE=1", $"/LOG={logPath}" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Das Setup konnte nicht gestartet werden.");
    }
}

/// <summary>
/// Checks the GitHub releases regularly and installs a newer version with the setup (silently, as the service runs as
/// SYSTEM). Remembers the last attempt in <c>updates\state.json</c> in the data directory, so after the restart it can
/// tell whether the update worked, and so a failing version is not retried in a loop.
/// </summary>
public sealed class UpdateService : BackgroundService
{
    /// <summary>A failed version is tried again on its own only after this time (the user can start it at once).</summary>
    internal static readonly TimeSpan RetryFailedAfter = TimeSpan.FromDays(3);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly GitHubReleaseClient _releases;
    private readonly ISetupLauncher _launcher;
    private readonly IOptionsMonitor<UpdateOptions> _options;
    private readonly UpdateEnvironment _environment;
    private readonly TimeProvider _time;
    private readonly ILogger<UpdateService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _lock = new();
    private readonly Version? _current;

    private UpdateState _state;
    private ReleaseInfo? _latest;
    private DateTimeOffset? _lastChecked;
    private int? _progress;
    private string? _message;
    private DateTimeOffset _installingSince;

    public UpdateService(
        GitHubReleaseClient releases,
        ISetupLauncher launcher,
        IOptionsMonitor<UpdateOptions> options,
        UpdateEnvironment environment,
        UserSettingsStore settings,
        TimeProvider time,
        ILogger<UpdateService> logger)
    {
        _releases = releases;
        _launcher = launcher;
        _options = options;
        _environment = environment;
        _time = time;
        _logger = logger;
        _current = ReleaseVersion.Parse(environment.CurrentVersion);
        Folder = Path.Combine(settings.Directory, "updates");
        _state = CanInstall ? UpdateState.Idle : UpdateState.Disabled;
        _message = CanInstall ? null : "Automatische Updates gibt es nur in der Windows-Installation.";
        if (CanInstall)
        {
            ReadLastAttempt();
        }
    }

    /// <summary>Downloaded setups, their logs and the last attempt; inside the data directory (administrators and SYSTEM only).</summary>
    public string Folder { get; }

    private bool CanInstall => _environment.CanInstall && _current is not null;

    public UpdateStatus GetStatus()
    {
        lock (_lock)
        {
            return new UpdateStatus(
                _state,
                _current is null ? _environment.CurrentVersion : ReleaseVersion.Format(_current),
                _latest is null ? null : ReleaseVersion.Format(_latest.Version),
                _latest?.Page,
                _options.CurrentValue.AutoInstall,
                CanInstall,
                _lastChecked,
                _progress,
                _message);
        }
    }

    /// <summary>Looks for a new version; installs it when <paramref name="install"/> is set or automatic updates are on.</summary>
    public async Task<UpdateStatus> CheckAsync(bool install, CancellationToken cancellationToken)
    {
        if (!CanInstall)
        {
            return GetStatus();
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The setup stops this service. If it still runs a while later, the setup did not get that far.
            if (GetStatus().State == UpdateState.Installing && _time.GetUtcNow() - _installingSince < TimeSpan.FromMinutes(15))
            {
                return GetStatus();
            }

            Set(UpdateState.Checking, message: "Suche nach Updates …");
            var options = _options.CurrentValue;
            ReleaseInfo? latest;
            try
            {
                latest = await _releases.GetLatestAsync(UpdateOptions.Repository, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Checking for updates failed");
                Set(UpdateState.Error, message: "Die Suche nach Updates hat nicht geklappt (GitHub nicht erreichbar).");
                return GetStatus();
            }

            lock (_lock)
            {
                _latest = latest;
                _lastChecked = _time.GetUtcNow();
            }

            if (latest is null || latest.Version <= _current!)
            {
                Set(UpdateState.UpToDate, message: "LowBaller ist auf dem neuesten Stand.");
                return GetStatus();
            }

            if (latest.SetupUrl is null || latest.ChecksumUrl is null)
            {
                Set(UpdateState.Available, message: $"Version {ReleaseVersion.Format(latest.Version)} ist erschienen, das Setup wird noch gebaut.");
                return GetStatus();
            }

            var automatic = !install;
            if (automatic && (!options.AutoInstall || FailedRecently(latest.Version)))
            {
                Set(UpdateState.Available, message: $"Update auf Version {ReleaseVersion.Format(latest.Version)} verfügbar.");
                return GetStatus();
            }

            await InstallAsync(latest, cancellationToken).ConfigureAwait(false);
            return GetStatus();
        }
        finally
        {
            _gate.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!CanInstall)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(Math.Max(0, _options.CurrentValue.FirstCheckDelayMinutes)), _time, stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                await CheckAsync(install: false, stoppingToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromHours(Math.Max(1, _options.CurrentValue.CheckIntervalHours)), _time, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Service stops.
        }
    }

    private async Task InstallAsync(ReleaseInfo release, CancellationToken cancellationToken)
    {
        var version = ReleaseVersion.Format(release.Version);
        Set(UpdateState.Downloading, progress: 0, message: $"Update auf Version {version} wird heruntergeladen …");
        try
        {
            Directory.CreateDirectory(Folder);
            foreach (var old in Directory.EnumerateFiles(Folder, "LowBaller-Setup-*.exe"))
            {
                File.Delete(old);
            }

            var setupPath = Path.Combine(Folder, $"LowBaller-Setup-{version}.exe");
            var progress = new Progress<int>(percent => Set(UpdateState.Downloading, progress: percent, message: $"Update auf Version {version} wird heruntergeladen …"));
            await _releases.DownloadSetupAsync(release, setupPath, progress, cancellationToken).ConfigureAwait(false);

            WriteAttempt(new UpdateAttempt(version, ReleaseVersion.Format(_current!), _time.GetUtcNow()));
            _installingSince = _time.GetUtcNow();
            Set(UpdateState.Installing, message: $"Version {version} wird installiert. LowBaller startet gleich neu.");
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Installing LowBaller {Version}", version);
            }

            _launcher.Launch(setupPath, Path.Combine(Folder, $"setup-{version}.log"));
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception
            or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "Installing update {Version} failed", version);
            Set(UpdateState.Error, message: exception is InvalidOperationException
                ? exception.Message
                : $"Das Update auf Version {version} hat nicht geklappt. Es wird später erneut versucht.");
        }
    }

    private void Set(UpdateState state, int? progress = null, string? message = null)
    {
        lock (_lock)
        {
            _state = state;
            _progress = progress;
            _message = message;
        }
    }

    private string AttemptFile => Path.Combine(Folder, "state.json");

    private bool FailedRecently(Version version)
    {
        var attempt = ReadAttempt();
        return attempt is not null
            && ReleaseVersion.Parse(attempt.Version) == version
            && _time.GetUtcNow() - attempt.At < RetryFailedAfter;
    }

    /// <summary>After the restart: did the setup install the version it was started for?</summary>
    private void ReadLastAttempt()
    {
        var attempt = ReadAttempt();
        if (attempt is null || ReleaseVersion.Parse(attempt.Version) is not { } target)
        {
            return;
        }

        if (target <= _current!)
        {
            _message = $"Auf Version {ReleaseVersion.Format(_current!)} aktualisiert.";
            try
            {
                File.Delete(AttemptFile);
                foreach (var setup in Directory.EnumerateFiles(Folder, "LowBaller-Setup-*.exe"))
                {
                    File.Delete(setup);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(exception, "Cleaning up the update folder failed");
            }
        }
        else
        {
            // The setup started but this is still the old version: it failed (details in its log in the update folder).
            _state = UpdateState.Error;
            _message = $"Das Update auf Version {attempt.Version} ist fehlgeschlagen. Details: {Path.Combine(Folder, $"setup-{attempt.Version}.log")}";
        }
    }

    private UpdateAttempt? ReadAttempt()
    {
        try
        {
            return File.Exists(AttemptFile) ? JsonSerializer.Deserialize<UpdateAttempt>(File.ReadAllText(AttemptFile)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void WriteAttempt(UpdateAttempt attempt) => File.WriteAllText(AttemptFile, JsonSerializer.Serialize(attempt, JsonOptions));

    private sealed record UpdateAttempt(string Version, string FromVersion, DateTimeOffset At);

    public override void Dispose()
    {
        _gate.Dispose();
        base.Dispose();
    }
}
