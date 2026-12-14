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

    /// <summary>
    /// Path of an <c>ollama.exe</c> (or <c>ollama</c>) that LowBaller may start itself when nothing answers at
    /// <see cref="BaseUrl"/>. Set by the Windows setup. Without it LowBaller only uses an Ollama that is already running.
    /// </summary>
    public string? ExecutablePath { get; set; }

    /// <summary>Model folder for an Ollama started by LowBaller (<c>OLLAMA_MODELS</c>). Empty: Ollama's default.</summary>
    public string? ModelsDirectory { get; set; }

    /// <summary>Download the model on first use when it is missing (with progress in the status).</summary>
    public bool AutoPullModel { get; set; } = true;

    /// <summary>How long a started Ollama may take until it answers.</summary>
    public TimeSpan StartupTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long loading the model into memory may take (first load from disk can be slow).</summary>
    public TimeSpan LoadTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// An Ollama started by LowBaller is stopped again after this long without a request, so GPU and memory are free.
    /// Empty: same as <see cref="KeepAlive"/>. An Ollama that was already running is never stopped.
    /// </summary>
    public TimeSpan? IdleShutdown { get; set; }

    public bool IsConfigured => BaseUrl is not null && !string.IsNullOrWhiteSpace(Model);

    /// <summary>
    /// True when nobody set an address and <see cref="BaseUrl"/> is only Ollama's default on this machine. Then the
    /// local model is used in mode Local (switchable at runtime), but Auto does not prefer it over Claude.
    /// </summary>
    public bool UsesImplicitBaseUrl { get; set; }

    /// <summary>True when LowBaller can start Ollama itself.</summary>
    public bool CanStartProcess => !string.IsNullOrWhiteSpace(ExecutablePath);

    /// <summary>Default address of a local Ollama.</summary>
    public static Uri DefaultBaseUrl { get; } = new("http://127.0.0.1:11434/");

    /// <summary>Parses Ollama's duration format ("30m", "1h", "90s", "300") for the idle bookkeeping.</summary>
    public static TimeSpan ParseKeepAlive(string? value)
    {
        var fallback = TimeSpan.FromMinutes(5);
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var text = value.Trim();
        var unit = char.ToLowerInvariant(text[^1]);
        var number = char.IsDigit(unit) ? text : text[..^1];
        if (!double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount < 0)
        {
            return fallback;
        }

        return unit switch
        {
            'h' => TimeSpan.FromHours(amount),
            'm' => TimeSpan.FromMinutes(amount),
            _ => TimeSpan.FromSeconds(amount),
        };
    }

    public TimeSpan EffectiveIdleShutdown => IdleShutdown ?? ParseKeepAlive(KeepAlive);
}
