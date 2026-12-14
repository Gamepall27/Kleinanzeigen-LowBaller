using System.Security.Cryptography;
using System.Text;

namespace LowBaller.Infrastructure.Settings;

/// <summary>Encrypts secrets (API keys) before they are written to the settings file.</summary>
public interface ISecretProtector
{
    string Protect(string secret);

    /// <returns>The secret, or null when the value cannot be decrypted (e.g. file copied from another machine).</returns>
    string? Unprotect(string stored);
}

/// <summary>
/// Windows: DPAPI bound to this machine (<c>LocalMachine</c> scope), so the Windows service and the setup (running as
/// administrator) can both read the key, while a copy of the file on another machine is useless. The settings folder
/// itself is readable only by administrators and the service. Other systems: the value is stored as is and the file
/// gets owner-only permissions (Docker deployments usually pass keys as environment variables anyway).
/// </summary>
public sealed class SecretProtector : ISecretProtector
{
    private const string DpapiPrefix = "dpapi:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LowBaller.Settings.v1");

    public string Protect(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (!OperatingSystem.IsWindows())
        {
            return secret;
        }

        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Entropy, DataProtectionScope.LocalMachine);
        return DpapiPrefix + Convert.ToBase64String(bytes);
    }

    public string? Unprotect(string stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (!stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            return stored;
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored[DpapiPrefix.Length..]), Entropy, DataProtectionScope.LocalMachine);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
