namespace LowBaller.Infrastructure.Ai;

/// <summary>Which AI the server uses for product recognition (and, with Claude, for web research).</summary>
public enum AiMode
{
    /// <summary>As before the switch existed: the local model when an Ollama address is set, otherwise Claude.</summary>
    Auto,

    /// <summary>Local model via Ollama (Qwen). Claude is not used, no web research.</summary>
    Local,

    /// <summary>Claude with the user's own Anthropic key, including web research. Ollama is not used.</summary>
    Anthropic,
}

/// <summary>Runtime AI settings (<c>Ai:Mode</c>). Can change while the server runs, see <c>UserSettingsStore</c>.</summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public AiMode Mode { get; set; } = AiMode.Auto;
}
