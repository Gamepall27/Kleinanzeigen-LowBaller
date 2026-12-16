using System.Reflection;

namespace LowBaller.Api;

/// <summary>Version of this build (set by the release workflow with -p:Version), without the commit suffix.</summary>
public static class AppVersion
{
    public static string Current { get; } =
        (typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev").Split('+')[0];

    /// <summary>Numeric version (0.2.0, without "-beta"), compared with the releases by the updater.</summary>
    public static string Numeric { get; } = typeof(AppVersion).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}" : "0.0.0";
}
