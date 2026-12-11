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
    public required bool IsSimulated { get; init; }

    /// <summary>True when AI recognised the product or collected comparables. The UI labels such results.</summary>
    public bool IsAiAssisted { get; init; }
    public required DateTimeOffset AnalyzedAt { get; init; }
}
