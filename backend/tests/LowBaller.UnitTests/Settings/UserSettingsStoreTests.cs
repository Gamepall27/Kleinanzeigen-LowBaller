using LowBaller.Infrastructure.Settings;
using Microsoft.Extensions.Configuration;

namespace LowBaller.UnitTests.Settings;

public sealed class UserSettingsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lowballer-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Missing_file_means_no_settings()
    {
        var store = new UserSettingsStore(_directory, new SecretProtector());

        Assert.Empty(store.Read());
    }

    [Fact]
    public void Writes_nested_json_and_reads_it_back_as_configuration_keys()
    {
        var store = new UserSettingsStore(_directory, new SecretProtector());

        store.Update(new Dictionary<string, string?> { ["Ai:Mode"] = "Local", ["Ai:Ollama:Model"] = "qwen3.5:4b", ["Ai:Anthropic:ApiKey"] = "sk-ant-geheim" });
        store.Update(new Dictionary<string, string?> { ["Ai:Ollama:Model"] = null });

        var values = store.Read();
        Assert.Equal("Local", values["Ai:Mode"]);
        Assert.Equal("sk-ant-geheim", values["Ai:Anthropic:ApiKey"]);
        Assert.False(values.ContainsKey("Ai:Ollama:Model"));
        Assert.Contains("\"Mode\": \"Local\"", File.ReadAllText(store.FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_file_is_readable_only_by_its_owner()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var store = new UserSettingsStore(_directory, new SecretProtector());
        store.Update(new Dictionary<string, string?> { ["Ai:Anthropic:ApiKey"] = "sk-ant-geheim" });

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.FilePath));
    }

    [Fact]
    public void Secrets_that_cannot_be_decrypted_are_ignored()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "settings.json"), """{ "Ai": { "Mode": "Anthropic", "Anthropic": { "ApiKey": "dpapi:AAAA" } } }""");
        var store = new UserSettingsStore(_directory, new SecretProtector());

        var values = store.Read();

        Assert.Equal("Anthropic", values["Ai:Mode"]);
        Assert.False(values.ContainsKey("Ai:Anthropic:ApiKey"));
    }

    [Fact]
    public void A_broken_file_does_not_stop_the_server()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "settings.json"), "{ kaputt");

        Assert.Empty(new UserSettingsStore(_directory, new SecretProtector()).Read());
    }

    [Fact]
    public void Wins_over_earlier_configuration_sources_and_reloads_on_change()
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Mode"] = "Auto" });
        var store = builder.AddLowBallerUserSettings(_directory);
        var configuration = builder.Build();
        Assert.Equal("Auto", configuration["Ai:Mode"]);

        var reloaded = false;
        configuration.GetReloadToken().RegisterChangeCallback(_ => reloaded = true, null);
        store.Update(new Dictionary<string, string?> { ["Ai:Mode"] = "Local" });

        Assert.Equal("Local", configuration["Ai:Mode"]);
        Assert.True(reloaded);
    }

    [Fact]
    public void Protector_round_trips()
    {
        var protector = new SecretProtector();

        var stored = protector.Protect("sk-ant-geheim");

        Assert.Equal("sk-ant-geheim", protector.Unprotect(stored));
        if (OperatingSystem.IsWindows())
        {
            Assert.StartsWith("dpapi:", stored, StringComparison.Ordinal);
        }
    }
}
