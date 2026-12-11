using LowBaller.Application.Statistics;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Domain.Valuation;
using Microsoft.Extensions.Options;

namespace LowBaller.Application.Valuation;

public interface IMarketValuationService
{
    ValuationResult Valuate(ProductIdentification target, IReadOnlyList<ComparableListing> comparables, IReadOnlyList<string> dataSources);
}

/// <summary>
/// Statistical market value estimation. Never based on an AI guess: the value is the weighted median of
/// cleaned, condition-normalised comparables, with an interquartile price range and a transparent,
/// heuristic confidence score.
/// </summary>
public sealed class MarketValuationService(
    IComparableListingService comparableListingService,
    IOptions<ValuationOptions> options,
    TimeProvider timeProvider) : IMarketValuationService
{
    public const string MethodDescription =
        "Gewichteter Median (Quelle × Aktualität × Ähnlichkeit), Ausreißer per IQR-Zäunen und MAD-z-Score entfernt, zustandsnormalisiert";

    private readonly ValuationOptions _options = options.Value;

    public ValuationResult Valuate(ProductIdentification target, IReadOnlyList<ComparableListing> comparables, IReadOnlyList<string> dataSources)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(comparables);
        ArgumentNullException.ThrowIfNull(dataSources);

        var now = timeProvider.GetUtcNow();
        var warnings = new List<string>();
        var isSimulated = comparables.Any(listing => listing.IsSimulated);
        if (isSimulated)
        {
            warnings.Add("Simulierte Testdaten – kein realer Marktwert.");
        }

        var prepared = comparableListingService.Prepare(target, comparables, now).ToList();
        var candidates = prepared.Where(c => c.ExclusionReason is null && c.Weight > 0).ToList();

        // Outlier detection on condition-normalised prices.
        var prices = candidates.Select(c => (double)c.NormalizedPrice).ToArray();
        var outlierFlags = RobustStatistics.DetectOutliers(
            prices,
            _options.OutlierIqrMultiplier,
            _options.OutlierModifiedZThreshold,
            minimumRelativeDeviation: _options.OutlierMinimumRelativeDeviation);
        var outlierCount = 0;
        for (var i = 0; i < candidates.Count; i++)
        {
            if (!outlierFlags[i])
            {
                continue;
            }

            var index = prepared.IndexOf(candidates[i]);
            prepared[index] = candidates[i] with { IsOutlier = true, Weight = 0, ExclusionReason = "Statistischer Ausreißer" };
            outlierCount++;
        }

        var used = prepared.Where(c => c.ExclusionReason is null && c.Weight > 0).ToList();
        var soldCount = used.Count(c => c.Listing.PriceType == PricePointType.Sold);
        var activeCount = used.Count(c => c.Listing.PriceType == PricePointType.ActiveListing);
        var effectiveSampleSize = RobustStatistics.EffectiveSampleSize(used.Select(c => c.Weight).ToArray());

        if (target.HasMultipleProducts)
        {
            warnings.Add("Mehrere Produkte in der Anzeige – Bewertung bezieht sich nur auf das erkannte Hauptprodukt.");
        }

        if (target.Confidence < _options.MinimumIdentificationConfidence)
        {
            warnings.Add("Produkt konnte nicht sicher genug identifiziert werden.");
            return Insufficient(prepared, used, soldCount, activeCount, now, dataSources, warnings, isSimulated);
        }

        if (used.Count < _options.MinimumSampleSize || effectiveSampleSize < _options.MinimumEffectiveSampleSize)
        {
            warnings.Add($"Zu wenige vergleichbare Preise ({used.Count}) für eine belastbare Schätzung.");
            return Insufficient(prepared, used, soldCount, activeCount, now, dataSources, warnings, isSimulated);
        }

        var weighted = used.Select(c => ((double)c.NormalizedPrice, c.Weight)).ToArray();
        var plain = used.Select(c => (double)c.NormalizedPrice).ToArray();
        var weightedMedian = RobustStatistics.WeightedMedian(weighted);
        var weightedP25 = RobustStatistics.WeightedPercentile(weighted, 0.25);
        var weightedP75 = RobustStatistics.WeightedPercentile(weighted, 0.75);

        var targetFactor = ComputeTargetFactor(target, warnings);
        var estimate = weightedMedian * targetFactor;
        var lower = weightedP25 * targetFactor;
        var upper = weightedP75 * targetFactor;

        // Small samples get a wider band so the range is not falsely precise.
        var sampleFactor = Math.Min(1, effectiveSampleSize / _options.SaturatingSampleSize);
        var minimumHalfWidth = estimate * (0.05 + (0.15 * (1 - sampleFactor)));
        lower = Math.Min(lower, estimate - minimumHalfWidth);
        upper = Math.Max(upper, estimate + minimumHalfWidth);

        var median = RobustStatistics.Median(plain);
        var iqr = RobustStatistics.InterquartileRange(plain);
        var confidence = ComputeConfidence(target, used, effectiveSampleSize, median, iqr, now, out var breakdown);

        if (target.Condition == ItemCondition.Defective)
        {
            confidence = Math.Min(confidence, _options.DefectiveConfidenceCap);
            warnings.Add("Defektes Gerät: Wert = Vergleichswert funktionsfähiger Geräte mit pauschalem Defektabschlag (Schätzung).");
        }

        if (target.Condition == ItemCondition.Unknown)
        {
            warnings.Add("Zustand nicht erkannt – durchschnittlicher Gebrauchtzustand angenommen.");
        }

        if (soldCount == 0)
        {
            warnings.Add("Keine tatsächlichen Verkaufspreise – Schätzung basiert auf Angebotspreisen.");
        }

        return new ValuationResult
        {
            Status = ValuationStatus.Estimated,
            EstimatedMarketValue = RoundPrice(estimate),
            LowerMarketValue = RoundPrice(Math.Max(0, lower)),
            UpperMarketValue = RoundPrice(upper),
            ConfidenceScore = confidence,
            SampleSize = used.Count,
            SoldSampleSize = soldCount,
            ActiveListingSampleSize = activeCount,
            ComparableListings = prepared,
            ValuationTimestamp = now,
            ValuationMethod = MethodDescription,
            DataSources = dataSources,
            ValuationWarnings = warnings,
            IsSimulated = isSimulated,
            ConfidenceBreakdown = breakdown,
            Statistics = new ValuationStatistics
            {
                Median = Round2(median),
                WeightedMedian = Round2(weightedMedian),
                Mean = Round2(RobustStatistics.Mean(plain)),
                P25 = Round2(RobustStatistics.Percentile(plain, 0.25)),
                P75 = Round2(RobustStatistics.Percentile(plain, 0.75)),
                InterquartileRange = Round2(iqr),
                MedianAbsoluteDeviation = Round2(RobustStatistics.MedianAbsoluteDeviation(plain)),
                OutliersRemoved = outlierCount,
            },
        };
    }

    /// <summary>Rounds to whole euros below 100 € and to 5 € steps above, to avoid false precision.</summary>
    public static decimal RoundPrice(double value)
    {
        var rounded = value < 100 ? Math.Round(value) : Math.Round(value / 5) * 5;
        return (decimal)rounded;
    }

    private static decimal Round2(double value) => decimal.Round((decimal)value, 2);

    private double ComputeTargetFactor(ProductIdentification target, List<string> warnings)
    {
        var factor = _options.ConditionFactors.GetValueOrDefault(target.Condition, 1);

        if (target.BatteryHealthPercent is { } battery)
        {
            if (battery < 80)
            {
                factor *= 0.93;
                warnings.Add($"Akkukapazität {battery} % – Abschlag berücksichtigt.");
            }
            else if (battery < 85)
            {
                factor *= 0.97;
            }
        }

        if (target.OriginalPackaging == true && target.Condition != ItemCondition.New)
        {
            factor *= 1.02;
        }

        if (target.HasWarranty)
        {
            factor *= 1.03;
        }

        return factor;
    }

    private int ComputeConfidence(
        ProductIdentification target,
        IReadOnlyList<WeightedComparable> used,
        double effectiveSampleSize,
        double median,
        double iqr,
        DateTimeOffset now,
        out IReadOnlyList<ConfidenceComponent> breakdown)
    {
        var totalWeight = used.Sum(c => c.Weight);
        var soldShare = used.Where(c => c.Listing.PriceType == PricePointType.Sold).Sum(c => c.Weight) / totalWeight;
        var similarity = used.Sum(c => c.Similarity * c.Weight) / totalWeight;
        var relativeSpread = median <= 0 ? 1 : iqr / median;
        var dispersion = 1 - Math.Clamp(relativeSpread / 0.5, 0, 1);
        var recency = used.Average(c => Math.Pow(0.5, Math.Max(0, (now - c.Listing.ObservedAt).TotalDays) / _options.TimeDecayHalfLifeDays));
        var sampleSize = Math.Min(1, effectiveSampleSize / _options.SaturatingSampleSize);

        var components = new List<ConfidenceComponent>
        {
            Component(ConfidenceComponentNames.SampleSize, sampleSize),
            Component(ConfidenceComponentNames.SoldShare, soldShare),
            Component(ConfidenceComponentNames.Similarity, similarity),
            Component(ConfidenceComponentNames.Dispersion, dispersion),
            Component(ConfidenceComponentNames.Recency, recency),
            Component(ConfidenceComponentNames.Identification, Math.Clamp(target.Confidence, 0, 1)),
        };

        var weightSum = components.Sum(c => c.Weight);
        var score = weightSum <= 0 ? 0 : components.Sum(c => c.Value * c.Weight) / weightSum;
        breakdown = components;
        return (int)Math.Round(Math.Clamp(score, 0, 1) * 100);
    }

    private ConfidenceComponent Component(string name, double value) =>
        new(name, Math.Round(value, 3), _options.ConfidenceWeights.GetValueOrDefault(name, 0));

    private static ValuationResult Insufficient(
        IReadOnlyList<WeightedComparable> prepared,
        IReadOnlyList<WeightedComparable> used,
        int soldCount,
        int activeCount,
        DateTimeOffset now,
        IReadOnlyList<string> dataSources,
        IReadOnlyList<string> warnings,
        bool isSimulated) => new()
    {
        Status = ValuationStatus.InsufficientData,
        ConfidenceScore = 0,
        SampleSize = used.Count,
        SoldSampleSize = soldCount,
        ActiveListingSampleSize = activeCount,
        ComparableListings = prepared,
        ValuationTimestamp = now,
        ValuationMethod = MethodDescription,
        DataSources = dataSources,
        ValuationWarnings = warnings,
        IsSimulated = isSimulated,
    };
}
