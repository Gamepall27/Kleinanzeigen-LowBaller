namespace LowBaller.Application.Statistics;

/// <summary>
/// Robust descriptive statistics used by the valuation engine. All methods are pure and deterministic.
/// </summary>
public static class RobustStatistics
{
    /// <summary>Scale factor that makes the MAD a consistent estimator of the standard deviation for normal data.</summary>
    public const double MadConsistencyConstant = 1.4826;

    public static double Mean(IReadOnlyCollection<double> values)
    {
        EnsureNotEmpty(values);
        return values.Average();
    }

    public static double Median(IReadOnlyCollection<double> values) => Percentile(values, 0.5);

    /// <summary>Percentile with linear interpolation between closest ranks (same as Excel PERCENTILE.INC).</summary>
    public static double Percentile(IReadOnlyCollection<double> values, double percentile)
    {
        EnsureNotEmpty(values);
        ArgumentOutOfRangeException.ThrowIfLessThan(percentile, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percentile, 1);

        var sorted = values.Order().ToArray();
        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        var position = percentile * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        var fraction = position - lower;
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * fraction);
    }

    /// <summary>
    /// Weighted percentile. Each value occupies a band proportional to its weight; the result is interpolated
    /// between band centres (values outside the outermost centres are clamped to min/max).
    /// With equal weights the weighted median equals the ordinary median.
    /// </summary>
    public static double WeightedPercentile(IReadOnlyList<(double Value, double Weight)> samples, double percentile)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfLessThan(percentile, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percentile, 1);

        var sorted = samples.Where(sample => sample.Weight > 0).OrderBy(sample => sample.Value).ToArray();
        if (sorted.Length == 0)
        {
            throw new ArgumentException("At least one sample with a positive weight is required.", nameof(samples));
        }

        if (sorted.Length == 1)
        {
            return sorted[0].Value;
        }

        var totalWeight = sorted.Sum(sample => sample.Weight);
        var centres = new double[sorted.Length];
        var cumulative = 0.0;
        for (var i = 0; i < sorted.Length; i++)
        {
            centres[i] = (cumulative + (sorted[i].Weight / 2)) / totalWeight;
            cumulative += sorted[i].Weight;
        }

        if (percentile <= centres[0])
        {
            return sorted[0].Value;
        }

        for (var i = 1; i < centres.Length; i++)
        {
            if (percentile <= centres[i])
            {
                var span = centres[i] - centres[i - 1];
                var fraction = span <= 0 ? 0 : (percentile - centres[i - 1]) / span;
                return sorted[i - 1].Value + ((sorted[i].Value - sorted[i - 1].Value) * fraction);
            }
        }

        return sorted[^1].Value;
    }

    public static double WeightedMedian(IReadOnlyList<(double Value, double Weight)> samples) => WeightedPercentile(samples, 0.5);

    public static double InterquartileRange(IReadOnlyCollection<double> values) =>
        Percentile(values, 0.75) - Percentile(values, 0.25);

    /// <summary>Raw median absolute deviation (not scaled).</summary>
    public static double MedianAbsoluteDeviation(IReadOnlyCollection<double> values)
    {
        var median = Median(values);
        return Median(values.Select(value => Math.Abs(value - median)).ToArray());
    }

    /// <summary>
    /// Flags outliers with two complementary robust rules: Tukey fences (Q1 − k·IQR, Q3 + k·IQR) and the
    /// modified z-score based on the MAD (Iglewicz &amp; Hoaglin, threshold 3.5). A value is an outlier if
    /// either rule flags it. With fewer than <paramref name="minimumSampleSize"/> values nothing is flagged.
    /// Values closer to the median than <paramref name="minimumRelativeDeviation"/> (e.g. 0.2 = 20 %) are never
    /// flagged, so tightly clustered samples do not lose their natural spread.
    /// </summary>
    public static bool[] DetectOutliers(
        IReadOnlyList<double> values,
        double iqrMultiplier = 1.5,
        double modifiedZThreshold = 3.5,
        int minimumSampleSize = 5,
        double minimumRelativeDeviation = 0)
    {
        ArgumentNullException.ThrowIfNull(values);
        var flags = new bool[values.Count];
        if (values.Count < minimumSampleSize)
        {
            return flags;
        }

        var q1 = Percentile(values.ToArray(), 0.25);
        var q3 = Percentile(values.ToArray(), 0.75);
        var iqr = q3 - q1;
        var lowerFence = q1 - (iqrMultiplier * iqr);
        var upperFence = q3 + (iqrMultiplier * iqr);

        var median = Median(values.ToArray());
        var mad = MedianAbsoluteDeviation(values.ToArray());

        for (var i = 0; i < values.Count; i++)
        {
            var value = values[i];
            var outsideFences = iqr > 0 && (value < lowerFence || value > upperFence);
            // With zero dispersion (MAD = 0) any value that differs from the median is infinitely far away;
            // the minimum relative deviation still protects values close to the median.
            var modifiedZ = mad > 0
                ? 0.6745 * Math.Abs(value - median) / mad
                : value.Equals(median) ? 0 : double.PositiveInfinity;
            var farEnough = median <= 0 || Math.Abs(value - median) / median >= minimumRelativeDeviation;
            flags[i] = farEnough && (outsideFences || modifiedZ > modifiedZThreshold);
        }

        return flags;
    }

    /// <summary>Kish effective sample size: (Σw)² / Σw².</summary>
    public static double EffectiveSampleSize(IReadOnlyCollection<double> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        var sum = weights.Sum();
        var sumOfSquares = weights.Sum(weight => weight * weight);
        return sumOfSquares <= 0 ? 0 : sum * sum / sumOfSquares;
    }

    private static void EnsureNotEmpty(IReadOnlyCollection<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            throw new ArgumentException("At least one value is required.", nameof(values));
        }
    }
}
