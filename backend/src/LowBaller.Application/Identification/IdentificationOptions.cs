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
}
