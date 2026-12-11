using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;

namespace LowBaller.Application.Valuation;

/// <summary>
/// Tunable parameters of the valuation engine. The defaults are documented heuristics, not calibrated values.
/// </summary>
public sealed class ValuationOptions
{
    public const string SectionName = "Valuation";

    /// <summary>Minimum number of cleaned comparables for an estimate.</summary>
    public int MinimumSampleSize { get; set; } = 4;

    /// <summary>Minimum Kish effective sample size for an estimate.</summary>
    public double MinimumEffectiveSampleSize { get; set; } = 3;

    /// <summary>Minimum identification confidence (0..1) for an estimate.</summary>
    public double MinimumIdentificationConfidence { get; set; } = 0.5;

    /// <summary>Comparables whose provider-assessed similarity is below this value are not used.</summary>
    public double MinimumComparableSimilarity { get; set; } = 0.35;

    /// <summary>Similarity factor for a different storage configuration (only for products outside the catalog).</summary>
    public double OtherConfigurationSimilarity { get; set; } = 0.5;

    public double TimeDecayHalfLifeDays { get; set; } = 30;
    public int MaximumComparableAgeDays { get; set; } = 180;
    public double OutlierIqrMultiplier { get; set; } = 1.5;
    public double OutlierModifiedZThreshold { get; set; } = 3.5;

    /// <summary>Prices within this relative distance from the median are never treated as outliers.</summary>
    public double OutlierMinimumRelativeDeviation { get; set; } = 0.2;

    /// <summary>Prices below this value (EUR) are considered implausible for a main product.</summary>
    public decimal MinimumPlausiblePrice { get; set; } = 5;

    /// <summary>Add shipping costs to comparable prices (buyer's total cost).</summary>
    public bool IncludeShippingInPrice { get; set; }

    /// <summary>Weight of each price type in the estimate. Sold prices count most.</summary>
    public Dictionary<PricePointType, double> SourceWeights { get; set; } = new()
    {
        [PricePointType.Sold] = 1.0,
        [PricePointType.Refurbished] = 0.6,
        [PricePointType.ActiveListing] = 0.5,
        [PricePointType.Dealer] = 0.4,
        [PricePointType.New] = 0,
    };

    /// <summary>
    /// Converts a price type to an equivalent private used sale price. Asking prices are usually above
    /// realised prices, dealer and refurbished prices include margin and warranty.
    /// </summary>
    public Dictionary<PricePointType, double> PriceTypeAdjustments { get; set; } = new()
    {
        [PricePointType.Sold] = 1.0,
        [PricePointType.ActiveListing] = 0.92,
        [PricePointType.Dealer] = 0.85,
        [PricePointType.Refurbished] = 0.85,
        [PricePointType.New] = 1.0,
    };

    /// <summary>Relative price level per condition (VeryGood = 1.0 is the reference).</summary>
    public Dictionary<ItemCondition, double> ConditionFactors { get; set; } = new()
    {
        [ItemCondition.New] = 1.12,
        [ItemCondition.LikeNew] = 1.04,
        [ItemCondition.VeryGood] = 1.0,
        [ItemCondition.Good] = 0.93,
        [ItemCondition.Acceptable] = 0.82,
        [ItemCondition.Defective] = 0.45,
        [ItemCondition.Unknown] = 0.95,
    };

    /// <summary>Weight of each component in the heuristic confidence score. Normalised internally.</summary>
    public Dictionary<string, double> ConfidenceWeights { get; set; } = new()
    {
        [ConfidenceComponentNames.SampleSize] = 0.25,
        [ConfidenceComponentNames.SoldShare] = 0.15,
        [ConfidenceComponentNames.Similarity] = 0.15,
        [ConfidenceComponentNames.Dispersion] = 0.20,
        [ConfidenceComponentNames.Recency] = 0.10,
        [ConfidenceComponentNames.Identification] = 0.15,
    };

    /// <summary>Effective sample size at which the sample-size component reaches its maximum.</summary>
    public double SaturatingSampleSize { get; set; } = 12;

    /// <summary>Upper bound for the confidence when the target device is defective.</summary>
    public int DefectiveConfidenceCap { get; set; } = 40;
}

public static class ConfidenceComponentNames
{
    public const string SampleSize = "Stichprobengröße";
    public const string SoldShare = "Anteil echter Verkaufspreise";
    public const string Similarity = "Produktähnlichkeit";
    public const string Dispersion = "Preisstreuung";
    public const string Recency = "Aktualität";
    public const string Identification = "Produkterkennung";
}
