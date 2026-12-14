namespace LowBaller.Infrastructure.Ai.Runtime;

/// <summary>State of the AI behind the current mode, as shown in the extension.</summary>
public enum AiRuntimeState
{
    /// <summary>Nothing loaded yet (or unloaded after the idle time). The next check starts it.</summary>
    Idle,

    /// <summary>Ollama is being started.</summary>
    Starting,

    /// <summary>The model is being downloaded (first use without a prepared model).</summary>
    DownloadingModel,

    /// <summary>The model is being loaded into memory.</summary>
    LoadingModel,

    /// <summary>The connection to the AI is being checked (Anthropic key).</summary>
    Connecting,

    Ready,

    /// <summary>The selected AI is not set up on this server (no Ollama, no key).</summary>
    NotConfigured,

    Error,
}

/// <param name="Progress">0 to 100 while a download runs, otherwise null.</param>
/// <param name="Message">Short German text for the user.</param>
public sealed record AiRuntimeStatus(AiRuntimeState State, int? Progress = null, string? Message = null)
{
    public bool IsBusy => State is AiRuntimeState.Starting or AiRuntimeState.DownloadingModel or AiRuntimeState.LoadingModel or AiRuntimeState.Connecting;
}
