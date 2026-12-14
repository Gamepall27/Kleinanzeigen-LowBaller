namespace LowBaller.Infrastructure.Updates;

/// <summary>Version numbers of releases ("v0.2.0", "0.2.0"). Pre-releases ("0.3.0-beta") are not installed.</summary>
public static class ReleaseVersion
{
    public static Version? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim().Split('+')[0];
        if (text.StartsWith('v') || text.StartsWith('V'))
        {
            text = text[1..];
        }

        if (text.Contains('-', StringComparison.Ordinal) || !Version.TryParse(text, out var version))
        {
            return null;
        }

        // 0.2 and 0.2.0 are the same version.
        return new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
    }

    /// <summary>"0.2.0" (or "0.2.0.1" when the fourth part is used).</summary>
    public static string Format(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Revision > 0 ? version.ToString(4) : version.ToString(3);
    }
}
