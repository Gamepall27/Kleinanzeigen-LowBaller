namespace LowBaller.Infrastructure.Updates;

/// <summary>
/// Automatic updates of the Windows installation from the GitHub releases of the project (section <c>Updates</c>).
/// <see cref="AutoInstall"/> is the user's switch in the popup and is stored in the user settings file.
/// </summary>
public sealed class UpdateOptions
{
    public const string SectionName = "Updates";

    /// <summary>Install a new version on its own (default). Off: only check and show "Update verfügbar".</summary>
    public bool AutoInstall { get; set; } = true;

    /// <summary>
    /// GitHub repository (owner/name) whose releases are installed. Fixed on purpose: the service runs as SYSTEM and
    /// executes what it downloads, so no setting may point it at another repository.
    /// </summary>
    public const string Repository = "Gamepall27/Kleinanzeigen-LowBaller";

    public double CheckIntervalHours { get; set; } = 12;

    /// <summary>Wait after the service started, so the first check does not slow down the start.</summary>
    public double FirstCheckDelayMinutes { get; set; } = 2;
}

/// <summary>Where this process runs and which version it is. Set by the API project.</summary>
/// <param name="CanInstall">
/// True only for the LowBaller Windows service installed by the setup; in Docker, during development and in tests
/// the updater does nothing and never contacts GitHub.
/// </param>
/// <param name="CurrentVersion">Version of this build, e.g. 0.2.0.</param>
public sealed record UpdateEnvironment(bool CanInstall, string CurrentVersion);
