using LowBaller.Domain.MarketData;

namespace LowBaller.Domain.Valuation;

public enum ValuationStatus
{
    /// <summary>A market value could be estimated.</summary>
    Estimated,

    /// <summary>Not enough comparable data for a reliable estimate. No value is reported.</summary>
    InsufficientData,
}

/// <summary>
/// A comparable listing together with the weight it received in the valuation.
/// </summary>
public sealed record WeightedComparable
{
    public required ComparableListing Listing { get; init; }

    /// <summary>Price after condition normalisation, in EUR.</summary>
    public required decimal NormalizedPrice { get; init; }

    public required double Weight { get; init; }
    public required double Similarity { get; init; }
    public bool IsOutlier { get; init; }
    public string? ExclusionReason { get; init; }

    /// <summary>How a computer compares with the target, e.g. "Gleiches Modell, andere Konfiguration".</summary>
    public string? Match { get; init; }
}

/// <summary>
/// Output of the statistical valuation engine.
/// </summary>
public sealed record ValuationResult
{
    public required ValuationStatus Status { get; init; }
    public decimal? EstimatedMarketValue { get; init; }
    public decimal? LowerMarketValue { get; init; }
    public decimal? UpperMarketValue { get; init; }

    /// <summary>
    /// Heuristic confidence score between 0 and 100. It is derived from data quality and is NOT a calibrated probability.
    /// </summary>
    public required int ConfidenceScore { get; init; }

    public required int SampleSize { get; init; }
    public required int SoldSampleSize { get; init; }
    public required int ActiveListingSampleSize { get; init; }
    public required IReadOnlyList<WeightedComparable> ComparableListings { get; init; }
    public required DateTimeOffset ValuationTimestamp { get; init; }
    public required string ValuationMethod { get; init; }
    public required IReadOnlyList<string> DataSources { get; init; }
    public required IReadOnlyList<string> ValuationWarnings { get; init; }
    public required bool IsSimulated { get; init; }

    /// <summary>True when AI contributed to the result (product recognition or collected comparables).</summary>
    public bool IsAiAssisted { get; init; }

    public ValuationStatistics? Statistics { get; init; }
    public IReadOnlyList<ConfidenceComponent> ConfidenceBreakdown { get; init; } = [];
}

/// <summary>Descriptive statistics of the cleaned sample, for transparency.</summary>
public sealed record ValuationStatistics
{
    public required decimal Median { get; init; }
    public required decimal WeightedMedian { get; init; }
    public required decimal Mean { get; init; }
    public required decimal P25 { get; init; }
    public required decimal P75 { get; init; }
    public required decimal InterquartileRange { get; init; }
    public required decimal MedianAbsoluteDeviation { get; init; }
    public required int OutliersRemoved { get; init; }
}

/// <summary>One named component of the confidence score (value 0..1, weight in the sum).</summary>
public sealed record ConfidenceComponent(string Name, double Value, double Weight);
