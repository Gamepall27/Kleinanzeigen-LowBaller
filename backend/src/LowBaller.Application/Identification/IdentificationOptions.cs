namespace LowBaller.Application.Identification;

public sealed class IdentificationOptions
{
    public const string SectionName = "Identification";

    /// <summary>Below this confidence the optional AI extractor is consulted (if enabled).</summary>
    public double AiFallbackThreshold { get; set; } = 0.6;

    /// <summary>Upper bound for the confidence of AI-based identifications.</summary>
    public double MaxAiConfidence { get; set; } = 0.75;

    /// <summary>Minimum token similarity for a fuzzy alias match.</summary>
    public double MinFuzzyScore { get; set; } = 0.8;

    /// <summary>Allow the AI extractor to describe products that are not part of the reference catalog.</summary>
    public bool EnableDynamicProducts { get; set; } = true;

    /// <summary>Identification confidence for products derived only from the listing title (no catalog, no AI).</summary>
    public double FreeTextConfidence { get; set; } = 0.5;

    /// <summary>Maximum number of words in a search phrase derived from a listing title.</summary>
    public int MaxSearchQueryWords { get; set; } = 6;

    /// <summary>How long AI extraction results are cached per listing text.</summary>
    public TimeSpan AiResultCacheDuration { get; set; } = TimeSpan.FromDays(3);
}
