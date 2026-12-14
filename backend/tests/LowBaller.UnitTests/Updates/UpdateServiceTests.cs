using System.Net;
using System.Security.Cryptography;
using System.Text;
using LowBaller.Infrastructure.Settings;
using LowBaller.Infrastructure.Updates;
using LowBaller.UnitTests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Updates;

public sealed class UpdateServiceTests : IDisposable
{
    private const string Repo = "Gamepall27/Kleinanzeigen-LowBaller";
    private static readonly byte[] Setup = Encoding.UTF8.GetBytes("MZ fake setup");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lowballer-update-test-" + Guid.NewGuid().ToString("N"));
    private readonly FakeGitHub _github = new();
    private readonly FakeLauncher _launcher = new();
    private readonly FixedTimeProvider _time = new(TestData.Now);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private UpdateService Service(string current = "0.1.0", bool canInstall = true, bool autoInstall = true) => new(
        new GitHubReleaseClient(new SingleClientFactory(_github)),
        _launcher,
        new StaticOptions(new UpdateOptions { AutoInstall = autoInstall, Repository = Repo }),
        new UpdateEnvironment(canInstall, current),
        new UserSettingsStore(_directory, new SecretProtector()),
        _time,
        NullLogger<UpdateService>.Instance);

    [Theory]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData("0.2", "0.2.0")]
    [InlineData("1.0.0+abc123", "1.0.0")]
    [InlineData("v1.2.3.4", "1.2.3.4")]
    public void Parses_release_versions(string text, string expected) =>
        Assert.Equal(expected, ReleaseVersion.Format(ReleaseVersion.Parse(text)!));

    [Theory]
    [InlineData("v0.3.0-beta")]
    [InlineData("latest")]
    [InlineData("")]
    public void Ignores_pre_releases_and_garbage(string text) => Assert.Null(ReleaseVersion.Parse(text));

    [Fact]
    public async Task Outside_the_windows_service_nothing_is_checked()
    {
        var status = await Service(canInstall: false).CheckAsync(install: true, CancellationToken.None);

        Assert.Equal(UpdateState.Disabled, status.State);
        Assert.Equal(0, _github.Requests);
    }

    [Fact]
    public async Task Same_version_is_up_to_date()
    {
        _github.Release("v0.1.0");

        var status = await Service().CheckAsync(install: false, CancellationToken.None);

        Assert.Equal(UpdateState.UpToDate, status.State);
        Assert.Null(_launcher.SetupPath);
    }

    [Fact]
    public async Task Newer_version_is_downloaded_checked_and_installed()
    {
        _github.Release("v0.2.0");

        var service = Service();
        var status = await service.CheckAsync(install: false, CancellationToken.None);

        Assert.Equal(UpdateState.Installing, status.State);
        Assert.Equal("0.2.0", status.LatestVersion);
        Assert.NotNull(_launcher.SetupPath);
        Assert.Equal(Setup, File.ReadAllBytes(_launcher.SetupPath!));
        Assert.StartsWith(service.Folder, _launcher.SetupPath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_automatic_updates_the_new_version_is_only_announced()
    {
        _github.Release("v0.2.0");

        var service = Service(autoInstall: false);
        var status = await service.CheckAsync(install: false, CancellationToken.None);
        Assert.Equal(UpdateState.Available, status.State);
        Assert.Null(_launcher.SetupPath);

        // "Jetzt installieren" in the popup.
        status = await service.CheckAsync(install: true, CancellationToken.None);
        Assert.Equal(UpdateState.Installing, status.State);
        Assert.NotNull(_launcher.SetupPath);
    }

    [Fact]
    public async Task Wrong_checksum_is_refused()
    {
        _github.Release("v0.2.0", checksum: new string('0', 64));

        var status = await Service().CheckAsync(install: false, CancellationToken.None);

        Assert.Equal(UpdateState.Error, status.State);
        Assert.Contains("Prüfsumme", status.Message, StringComparison.Ordinal);
        Assert.Null(_launcher.SetupPath);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_directory, "updates"), "*.exe*"));
    }

    [Fact]
    public async Task Release_without_checksum_is_not_installed()
    {
        _github.Release("v0.2.0", withChecksum: false);

        var status = await Service().CheckAsync(install: false, CancellationToken.None);

        Assert.Equal(UpdateState.Available, status.State);
        Assert.Null(_launcher.SetupPath);
    }

    [Fact]
    public async Task Assets_from_another_repository_are_ignored()
    {
        _github.Release("v0.2.0", downloadBase: "https://github.com/someone-else/LowBaller/releases/download/v0.2.0/");

        var status = await Service().CheckAsync(install: false, CancellationToken.None);

        Assert.Equal(UpdateState.Available, status.State);
        Assert.Null(_launcher.SetupPath);
    }

    [Fact]
    public async Task After_the_restart_a_successful_update_is_reported_and_a_failed_one_not_retried_at_once()
    {
        _github.Release("v0.2.0");
        await Service().CheckAsync(install: false, CancellationToken.None);

        // The setup failed: the old version starts again.
        _launcher.SetupPath = null;
        var stillOld = Service("0.1.0");
        Assert.Equal(UpdateState.Error, stillOld.GetStatus().State);
        var status = await stillOld.CheckAsync(install: false, CancellationToken.None);
        Assert.Equal(UpdateState.Available, status.State);
        Assert.Null(_launcher.SetupPath);

        // Days later it is tried again.
        _time.Now += UpdateService.RetryFailedAfter + TimeSpan.FromHours(1);
        status = await Service("0.1.0").CheckAsync(install: false, CancellationToken.None);
        Assert.Equal(UpdateState.Installing, status.State);

        // This time it worked.
        var updated = Service("0.2.0");
        Assert.Equal("Auf Version 0.2.0 aktualisiert.", updated.GetStatus().Message);
        Assert.False(File.Exists(Path.Combine(updated.Folder, "state.json")));
    }

    [Fact]
    public async Task Github_down_is_an_error_not_an_exception()
    {
        _github.Fail = true;

        var status = await Service().CheckAsync(install: false, CancellationToken.None);

        Assert.Equal(UpdateState.Error, status.State);
    }

    private sealed class FakeGitHub : HttpMessageHandler
    {
        private readonly Dictionary<string, HttpResponseMessage> _responses = [];

        public int Requests { get; private set; }

        public bool Fail { get; set; }

        public void Release(string tag, string? checksum = null, bool withChecksum = true, string? downloadBase = null)
        {
            var version = tag.TrimStart('v');
            var setupName = $"LowBaller-Setup-{version}.exe";
            downloadBase ??= $"https://github.com/{Repo}/releases/download/{tag}/";
            var assets = $$"""{"name":"{{setupName}}","size":{{Setup.Length}},"browser_download_url":"{{downloadBase}}{{setupName}}"}""";
            if (withChecksum)
            {
                assets += $$""",{"name":"{{setupName}}.sha256","size":100,"browser_download_url":"{{downloadBase}}{{setupName}}.sha256"}""";
            }

            Add($"https://api.github.com/repos/{Repo}/releases/latest",
                $$"""{"tag_name":"{{tag}}","html_url":"https://github.com/{{Repo}}/releases/tag/{{tag}}","draft":false,"prerelease":false,"assets":[{{assets}}]}""");
            Add($"{downloadBase}{setupName}.sha256", $"{checksum ?? Convert.ToHexStringLower(SHA256.HashData(Setup))}  {setupName}\n");
            _responses[$"{downloadBase}{setupName}"] = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Setup) };
        }

        private void Add(string url, string body) => _responses[url] = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (Fail)
            {
                throw new HttpRequestException("offline");
            }

            if (!_responses.TryGetValue(request.RequestUri!.ToString(), out var response))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            // A response can only be read once: hand out a copy.
            var bytes = response.Content.ReadAsByteArrayAsync(cancellationToken).GetAwaiter().GetResult();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }

        protected override void Dispose(bool disposing)
        {
            foreach (var response in _responses.Values)
            {
                response.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class FakeLauncher : ISetupLauncher
    {
        public string? SetupPath { get; set; }

        public void Launch(string setupPath, string logPath) => SetupPath = setupPath;
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StaticOptions(UpdateOptions value) : IOptionsMonitor<UpdateOptions>
    {
        public UpdateOptions CurrentValue => value;

        public UpdateOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<UpdateOptions, string?> listener) => null;
    }
}
