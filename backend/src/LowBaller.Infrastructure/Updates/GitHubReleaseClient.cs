using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LowBaller.Infrastructure.Updates;

/// <summary>The newest release with a setup for Windows.</summary>
/// <param name="Version">Version from the tag.</param>
/// <param name="Tag">Tag, e.g. v0.2.0.</param>
/// <param name="Page">Release page on GitHub (for the popup).</param>
/// <param name="SetupUrl">LowBaller-Setup-&lt;version&gt;.exe, null when the build has not attached it yet.</param>
/// <param name="SetupSize">Size of the setup in bytes as GitHub reports it.</param>
/// <param name="ChecksumUrl">LowBaller-Setup-&lt;version&gt;.exe.sha256, null when missing.</param>
public sealed record ReleaseInfo(Version Version, string Tag, Uri Page, Uri? SetupUrl, long SetupSize, Uri? ChecksumUrl);

/// <summary>
/// Reads the latest release from the GitHub API and downloads its setup. Only assets of the configured repository are
/// accepted (download URL https://github.com/&lt;repo&gt;/releases/download/…), and the setup must match the SHA-256
/// checksum file that the release workflow attaches next to it.
/// </summary>
public sealed partial class GitHubReleaseClient(IHttpClientFactory httpClientFactory)
{
    public const string HttpClientName = "GitHubReleases";

    /// <summary>The setup is about 100 MB; anything far beyond that is not ours.</summary>
    internal const long MaxSetupBytes = 512L * 1024 * 1024;

    internal Uri ApiBase { get; set; } = new("https://api.github.com/");

    public async Task<ReleaseInfo?> GetLatestAsync(string repository, CancellationToken cancellationToken)
    {
        ValidateRepository(repository);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(ApiBase, $"repos/{repository}/releases/latest"));
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        using var response = await Client().SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;

        if (Bool(root, "draft") || Bool(root, "prerelease"))
        {
            return null;
        }

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        var version = ReleaseVersion.Parse(tag);
        if (tag is null || version is null || !Uri.TryCreate(root.GetProperty("html_url").GetString(), UriKind.Absolute, out var page))
        {
            return null;
        }

        var setupName = $"LowBaller-Setup-{tag.TrimStart('v', 'V')}.exe";
        Uri? setupUrl = null;
        Uri? checksumUrl = null;
        long setupSize = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                // Assets still being uploaded are listed too; only finished ones count.
                var state = asset.TryGetProperty("state", out var s) ? s.GetString() : "uploaded";
                if (name is null || url is null || state != "uploaded" || !IsAssetOfRepository(url, repository, name, out var uri))
                {
                    continue;
                }

                if (string.Equals(name, setupName, StringComparison.OrdinalIgnoreCase))
                {
                    setupUrl = uri;
                    setupSize = asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0;
                }
                else if (string.Equals(name, setupName + ".sha256", StringComparison.OrdinalIgnoreCase))
                {
                    checksumUrl = uri;
                }
            }
        }

        return new ReleaseInfo(version, tag, page, setupUrl, setupSize, checksumUrl);
    }

    /// <summary>Downloads the setup to <paramref name="targetPath"/> and checks its SHA-256. A mismatch deletes the file.</summary>
    public async Task DownloadSetupAsync(ReleaseInfo release, string targetPath, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (release.SetupUrl is null || release.ChecksumUrl is null)
        {
            throw new InvalidOperationException("Das Release enthält kein Setup mit Prüfsumme.");
        }

        if (release.SetupSize > MaxSetupBytes)
        {
            throw new InvalidOperationException("Das Setup im Release ist unerwartet groß.");
        }

        var expected = await GetChecksumAsync(release.ChecksumUrl, cancellationToken).ConfigureAwait(false);
        var partial = targetPath + ".partial";
        try
        {
            using (var response = await Client().GetAsync(release.SetupUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? release.SetupSize;
                if (total > MaxSetupBytes)
                {
                    throw new InvalidOperationException("Das Setup im Release ist unerwartet groß.");
                }

                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[81920];
                    long written = 0;
                    var lastPercent = -1;
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        written += read;
                        if (written > MaxSetupBytes)
                        {
                            throw new InvalidOperationException("Das Setup im Release ist unerwartet groß.");
                        }

                        hash.AppendData(buffer, 0, read);
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        if (total > 0 && progress is not null && (int)(written * 100 / total) is var percent && percent != lastPercent)
                        {
                            lastPercent = percent;
                            progress.Report(Math.Min(percent, 100));
                        }
                    }
                }

                var actual = Convert.ToHexString(hash.GetHashAndReset());
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Die Prüfsumme des heruntergeladenen Setups stimmt nicht. Das Update wurde verworfen.");
                }
            }

            File.Move(partial, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }
    }

    private async Task<string> GetChecksumAsync(Uri url, CancellationToken cancellationToken)
    {
        using var response = await Client().GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > 4096)
        {
            throw new InvalidOperationException("Die Prüfsummen-Datei ist ungültig.");
        }

        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var match = Sha256Pattern().Match(text);
        return match.Success ? match.Value : throw new InvalidOperationException("Die Prüfsummen-Datei ist ungültig.");
    }

    private HttpClient Client()
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        if (client.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LowBaller-Updater", "1.0"));
        }

        return client;
    }

    private static bool IsAssetOfRepository(string url, string repository, string name, out Uri uri)
    {
        var prefix = $"https://github.com/{repository}/releases/download/";
        if (Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            && parsed.Scheme == Uri.UriSchemeHttps
            && url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && url.EndsWith("/" + Uri.EscapeDataString(name), StringComparison.OrdinalIgnoreCase)
            && !url[prefix.Length..].Contains("..", StringComparison.Ordinal))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    internal static void ValidateRepository(string repository)
    {
        if (!RepositoryPattern().IsMatch(repository))
        {
            throw new InvalidOperationException($"Ungültiges Repository für Updates: {repository}");
        }
    }

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    [GeneratedRegex("\\b[0-9a-fA-F]{64}\\b")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")]
    private static partial Regex RepositoryPattern();
}
