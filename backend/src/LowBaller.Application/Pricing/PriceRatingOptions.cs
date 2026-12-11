namespace LowBaller.Application.Pricing;

/// <summary>
/// Thresholds (percent deviation of the asking price from the market value) for the colour classification.
/// </summary>
public sealed class PriceRatingOptions
{
    public const string SectionName = "PriceRating";

    /// <summary>Deviation at or below which an offer is exceptionally cheap (dark green).</summary>
    public double ExceptionallyCheapMaxDeviation { get; set; } = -25;

    /// <summary>Deviation at or below which an offer is cheap (green).</summary>
    public double CheapMaxDeviation { get; set; } = -10;

    /// <summary>Deviation below which an offer is still at market level (grey).</summary>
    public double MarketPriceMaxDeviation { get; set; } = 10;

    /// <summary>Deviation below which an offer is slightly overpriced (orange); above it is heavily overpriced (red).</summary>
    public double SlightlyOverpricedMaxDeviation { get; set; } = 25;

    /// <summary>Below this confidence no rating is shown.</summary>
    public int MinimumConfidence { get; set; } = 35;

    /// <summary>"Exceptionally cheap" requires at least this confidence; otherwise it is downgraded to "cheap".</summary>
    public int ExceptionallyCheapMinimumConfidence { get; set; } = 60;
}
