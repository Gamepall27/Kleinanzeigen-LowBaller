using LowBaller.Api.Cli;
using LowBaller.Infrastructure.Settings;

namespace LowBaller.IntegrationTests;

public sealed class ConfigureCommandTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lowballer-cli-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private (int Code, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = ConfigureCommand.Run(["--data-dir", _directory, .. args], output, error);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    public void Writes_mode_and_secrets_from_files_and_deletes_the_files()
    {
        var keyFile = Path.GetTempFileName();
        File.WriteAllText(keyFile, "sk-ant-test-0123456789abcdef\n");

        var (code, output, _) = Run("--mode", "anthropic", "--anthropic-key-file", keyFile, "--ebay-client-id", "id-123", "--show");

        Assert.Equal(0, code);
        Assert.False(File.Exists(keyFile));
        Assert.Contains("Ai:Anthropic:ApiKey = (gesetzt)", output, StringComparison.Ordinal);
        Assert.DoesNotContain("0123456789abcdef", output, StringComparison.Ordinal);
        var values = new UserSettingsStore(_directory, new SecretProtector()).Read();
        Assert.Equal("Anthropic", values["Ai:Mode"]);
        Assert.Equal("sk-ant-test-0123456789abcdef", values["Ai:Anthropic:ApiKey"]);
        Assert.Equal("id-123", values["MarketData:Ebay:ClientId"]);
    }

    [Fact]
    public void Sets_up_the_local_model()
    {
        var (code, _, _) = Run("--mode", "local", "--ollama-exe", "/opt/lowballer/ollama/ollama", "--ollama-models", "/var/lib/lowballer/models");

        Assert.Equal(0, code);
        var values = new UserSettingsStore(_directory, new SecretProtector()).Read();
        Assert.Equal("Local", values["Ai:Mode"]);
        Assert.Equal("/opt/lowballer/ollama/ollama", values["Ai:Ollama:ExecutablePath"]);
    }

    [Theory]
    [InlineData("--mode", "cloud")]
    [InlineData("--unbekannt")]
    [InlineData("--mode")]
    public void Rejects_invalid_arguments(params string[] args)
    {
        var (code, _, error) = Run(args);

        Assert.Equal(2, code);
        Assert.Contains("LowBaller configure", error, StringComparison.Ordinal);
    }
}
