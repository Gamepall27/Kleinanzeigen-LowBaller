namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Settings for the Claude API. The key is read from configuration (<c>Ai__Anthropic__ApiKey</c>) or from the
/// environment variable <c>ANTHROPIC_API_KEY</c>. It stays on the server and is never sent to the extension.
/// </summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Ai:Anthropic";

    public string? ApiKey { get; set; }

    /// <summary>Model id. Default: Claude Opus 5.5.</summary>
    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>Use Claude to recognise products that the rule-based catalog matching does not find.</summary>
    public bool EnableProductRecognition { get; set; } = true;

    /// <summary>Use Claude with web search to collect comparable prices (with verified source links).</summary>
    public bool EnableWebResearch { get; set; } = true;

    /// <summary>Maximum web searches per product variant. Each search is billed by Anthropic.</summary>
    public int MaxWebSearches { get; set; } = 5;

    /// <summary>Domains excluded from the web research. Kleinanzeigen itself is excluded by default (see ADR-06).</summary>
    public List<string> BlockedDomains { get; set; } = ["kleinanzeigen.de"];

    /// <summary>Maximum number of parallel Claude requests of this server.</summary>
    public int MaxConcurrentRequests { get; set; } = 4;

    /// <summary>Timeout of a single Claude request, counted from when it gets a concurrency slot.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Overall budget for one web research call including waiting for a free slot. Waiting must not eat the
    /// request's own time, otherwise a page with many new products times out although the API is healthy.
    /// </summary>
    public TimeSpan WebResearchBudget { get; set; } = TimeSpan.FromMinutes(5);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
