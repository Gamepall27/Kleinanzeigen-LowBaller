using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Ai.Runtime;

/// <summary>What the server reports about its AI to the extension.</summary>
/// <param name="Mode">The configured mode.</param>
/// <param name="ActiveBackend">The AI actually used: Local, Anthropic or null (none set up).</param>
/// <param name="Provider">Display name, e.g. "Ollama qwen3.5:4b" or "Claude".</param>
/// <param name="AnthropicKeyHint">Last four characters of the stored key, never the key itself.</param>
public sealed record AiStatusSnapshot(
    AiMode Mode,
    AiMode? ActiveBackend,
    string? Provider,
    AiRuntimeStatus Runtime,
    bool LocalAiAvailable,
    bool AnthropicKeyConfigured,
    string? AnthropicKeyHint);

/// <summary>Resolves the configured AI mode to the AI in use and brings that AI up on request.</summary>
public sealed class AiStatusService(
    IOptionsMonitor<AiOptions> aiOptions,
    OllamaRuntime ollama,
    AnthropicConnectionCheck anthropicCheck,
    AnthropicGateway anthropic)
{
    public OllamaRuntime Ollama => ollama;

    public AiMode Mode => aiOptions.CurrentValue.Mode;

    /// <summary>
    /// The AI used for recognition right now. Auto keeps the old rule: local model if set up and allowed to recognise
    /// products, else Claude, else a local model that only estimates component scores.
    /// </summary>
    public AiMode? ActiveBackend => Mode switch
    {
        AiMode.Local => AiMode.Local,
        AiMode.Anthropic => AiMode.Anthropic,
        _ when ollama.IsExplicitlyConfigured && ollama.RecognitionEnabled => AiMode.Local,
        _ when anthropic.Options.IsConfigured => AiMode.Anthropic,
        _ when ollama.IsExplicitlyConfigured => AiMode.Local,
        _ => null,
    };

    /// <summary>Whether the local model may be used at all (also for estimates next to Claude recognition in Auto).</summary>
    public bool LocalModelUsable => Mode switch
    {
        AiMode.Local => ollama.IsConfigured,
        AiMode.Anthropic => false,
        _ => ollama.IsExplicitlyConfigured,
    };

    public AiStatusSnapshot GetStatus()
    {
        var backend = ActiveBackend;
        var runtime = backend switch
        {
            AiMode.Local => ollama.Status,
            AiMode.Anthropic => anthropicCheck.Status,
            _ => new AiRuntimeStatus(AiRuntimeState.NotConfigured, Message: "Keine KI eingerichtet: Produkte werden nur über den Katalog erkannt."),
        };
        var provider = backend switch
        {
            AiMode.Local when ollama.IsConfigured => $"Ollama {ollama.ModelName}",
            AiMode.Anthropic when anthropic.Options.IsConfigured => "Claude",
            _ => null,
        };
        var key = anthropic.Options.ApiKey;
        return new AiStatusSnapshot(
            Mode,
            backend,
            provider,
            runtime,
            ollama.IsExplicitlyConfigured,
            !string.IsNullOrWhiteSpace(key),
            string.IsNullOrWhiteSpace(key) || key.Length < 8 ? null : key[^4..]);
    }

    /// <summary>Starts the AI of the current mode in the background (Ollama + model, or the key check).</summary>
    public Task StartWarmup() => ActiveBackend switch
    {
        AiMode.Local => ollama.StartWarmup(),
        AiMode.Anthropic => anthropicCheck.StartCheck(),
        _ => Task.CompletedTask,
    };
}
