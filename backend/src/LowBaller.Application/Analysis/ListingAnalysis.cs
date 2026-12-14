using LowBaller.Application.Pricing;
using LowBaller.Domain.Products;
using LowBaller.Domain.Valuation;

namespace LowBaller.Application.Analysis;

public enum AnalysisStatus
{
    /// <summary>Product identified and market value estimated.</summary>
    Analyzed,

    /// <summary>Product identified, but there is not enough data for an estimate.</summary>
    InsufficientData,

    /// <summary>The listing does not match a supported product.</summary>
    NotIdentified,

    /// <summary>The listing cannot be valued (wanted ad, give-away, accessory only, service offer).</summary>
    NotApplicable,
}

public sealed record ListingAnalysis
{
    public required string ListingId { get; init; }
    public required AnalysisStatus Status { get; init; }
    public string? StatusReason { get; init; }
    public decimal? AskingPrice { get; init; }
    public required ProductIdentification Product { get; init; }
    public ValuationResult? Valuation { get; init; }
    public double? PriceDeviationPercent { get; init; }
    public PriceRating Rating { get; init; } = PriceRating.InsufficientData;
    public NegotiationRecommendation? Negotiation { get; init; }
    public IReadOnlyList<string> Explanation { get; init; } = [];
    public IReadOnlyList<string> DepreciatingFactors { get; init; } = [];

    /// <summary>
    /// Breakdown of a combination offer: the main product first, then every further part. Empty for single products.
    /// The valuation's market value is then the sum of the valued parts.
    /// </summary>
    public IReadOnlyList<BundleItemValuation> Bundle { get; init; } = [];
    public required bool IsSimulated { get; init; }

    /// <summary>True when AI recognised the product or collected comparables. The UI labels such results.</summary>
    public bool IsAiAssisted { get; init; }
    public required DateTimeOffset AnalyzedAt { get; init; }
}

/// <summary>Value of one part of a combination offer.</summary>
public sealed record BundleItemValuation
{
    public required string Name { get; init; }
    public int Quantity { get; init; } = 1;

    /// <summary>Main, Product, Accessory, Game or Unspecified.</summary>
    public required string Kind { get; init; }

    public string? SearchQuery { get; init; }
    public decimal? UnitValue { get; init; }
    public decimal? TotalValue { get; init; }
    public decimal? LowerValue { get; init; }
    public decimal? UpperValue { get; init; }
    public int? ConfidenceScore { get; init; }
    public int SampleSize { get; init; }

    /// <summary>Why a part has no value (too vague, no data), or other remarks.</summary>
    public string? Note { get; init; }
}
