using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Ai.Runtime;

namespace LowBaller.Api.Contracts;

/// <summary>AI status for the extension (popup switch and the "AI is starting" notice).</summary>
/// <param name="Mode">Configured mode: Auto, Local or Anthropic.</param>
/// <param name="ActiveBackend">AI in use: Local, Anthropic, or null when none is set up.</param>
/// <param name="Provider">Display name of the AI in use, e.g. "Ollama qwen3.5:4b" or "Claude".</param>
/// <param name="State">Idle, Starting, DownloadingModel, LoadingModel, Connecting, Ready, NotConfigured or Error.</param>
/// <param name="Progress">Download progress in percent, only while downloading.</param>
/// <param name="Message">German text for the user.</param>
/// <param name="LocalAiAvailable">The local model (Ollama) is set up on this server.</param>
/// <param name="AnthropicKeyConfigured">An Anthropic key is stored on this server.</param>
/// <param name="AnthropicKeyHint">Last four characters of the stored key (local requests only).</param>
/// <param name="CanChangeSettings">True when this request may change mode and key (same machine).</param>
public sealed record AiStatusResponse(
    AiMode Mode,
    AiMode? ActiveBackend,
    string? Provider,
    AiRuntimeState State,
    int? Progress,
    string? Message,
    bool LocalAiAvailable,
    bool AnthropicKeyConfigured,
    string? AnthropicKeyHint,
    bool CanChangeSettings)
{
    public static AiStatusResponse From(AiStatusSnapshot status, bool canChangeSettings)
    {
        ArgumentNullException.ThrowIfNull(status);
        return new AiStatusResponse(
            status.Mode,
            status.ActiveBackend,
            status.Provider,
            status.Runtime.State,
            status.Runtime.Progress,
            status.Runtime.Message,
            status.LocalAiAvailable,
            status.AnthropicKeyConfigured,
            canChangeSettings ? status.AnthropicKeyHint : null,
            canChangeSettings);
    }
}

/// <summary>Change of the AI settings. Fields left out stay as they are.</summary>
public sealed record UpdateAiSettingsRequest
{
    public AiMode? Mode { get; init; }

    /// <summary>New Anthropic key. Stored encrypted on the server, never returned.</summary>
    public string? AnthropicApiKey { get; init; }

    public bool RemoveAnthropicApiKey { get; init; }
}
