using Microsoft.Extensions.Configuration;

namespace LowBaller.Infrastructure.Settings;

/// <summary>Where LowBaller keeps its own settings file.</summary>
public static class DataDirectory
{
    public const string ConfigurationKey = "LowBaller:DataDirectory";
    public const string EnvironmentVariable = "LOWBALLER_DATA_DIR";
    public const string SettingsFileName = "settings.json";

    /// <summary>
    /// <c>LowBaller:DataDirectory</c> or <c>LOWBALLER_DATA_DIR</c>; otherwise <c>%ProgramData%\LowBaller</c> on Windows
    /// and <c>~/.config/lowballer</c> elsewhere.
    /// </summary>
    public static string Resolve(IConfiguration? configuration = null)
    {
        var configured = configuration?[ConfigurationKey] ?? Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "LowBaller");
        }

        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(configHome))
        {
            configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(configHome, "lowballer");
    }
}
