namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Settings for a local model served by Ollama (e.g. Qwen). Used only to recognise products, never for prices.
/// The provider is active as soon as a base URL is set (<c>Ai__Ollama__BaseUrl</c> or <c>OLLAMA_URL</c>),
/// for example <c>http://localhost:11434</c> or the tailnet address of the machine that runs Ollama.
/// </summary>
public sealed class OllamaOptions
{
    public const string SectionName = "Ai:Ollama";

    public Uri? BaseUrl { get; set; }

    /// <summary>Model tag as shown by <c>ollama list</c>.</summary>
    public string Model { get; set; } = "qwen3.5:4b";

    public bool EnableProductRecognition { get; set; } = true;

    /// <summary>
    /// Thinking (reasoning) mode of hybrid models such as Qwen 3.x. Off by default: the extraction is short and
    /// thinking makes it several times slower on a laptop GPU without a noticeable gain.
    /// </summary>
    public bool Think { get; set; }

    /// <summary>A single local GPU handles requests one after another; more only makes each request slower.</summary>
    public int MaxConcurrentRequests { get; set; } = 1;

    /// <summary>Timeout of a single request, counted from when it gets a concurrency slot. The first request also loads the model.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>How long Ollama keeps the model in memory after a request (Ollama duration format).</summary>
    public string KeepAlive { get; set; } = "30m";

    /// <summary>Context window in tokens. Prompt (catalog) plus listing must fit.</summary>
    public int ContextLength { get; set; } = 8192;

    public bool IsConfigured => BaseUrl is not null && !string.IsNullOrWhiteSpace(Model);
}
