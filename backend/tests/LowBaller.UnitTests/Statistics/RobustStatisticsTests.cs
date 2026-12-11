using LowBaller.Application.Statistics;

namespace LowBaller.UnitTests.Statistics;

public sealed class RobustStatisticsTests
{
    [Fact]
    public void Median_of_odd_and_even_samples()
    {
        Assert.Equal(3, RobustStatistics.Median([5, 1, 3]));
        Assert.Equal(2.5, RobustStatistics.Median([4, 1, 3, 2]));
    }

    [Fact]
    public void Percentile_uses_linear_interpolation()
    {
        double[] values = [10, 20, 30, 40, 50];
        Assert.Equal(20, RobustStatistics.Percentile(values, 0.25));
        Assert.Equal(40, RobustStatistics.Percentile(values, 0.75));
        Assert.Equal(10, RobustStatistics.Percentile(values, 0));
        Assert.Equal(50, RobustStatistics.Percentile(values, 1));
        Assert.Equal(20, RobustStatistics.InterquartileRange(values));
    }

    [Fact]
    public void Mean_is_arithmetic_mean() => Assert.Equal(4, RobustStatistics.Mean([2, 4, 6]));

    [Fact]
    public void Weighted_median_with_equal_weights_equals_median()
    {
        double[] values = [100, 120, 130, 150, 400];
        var weighted = values.Select(v => (v, 1.0)).ToArray();
        Assert.Equal(RobustStatistics.Median(values), RobustStatistics.WeightedMedian(weighted), 6);
    }

    [Fact]
    public void Weighted_median_moves_towards_heavy_values()
    {
        (double, double)[] samples = [(100, 1), (200, 1), (300, 10)];
        Assert.True(RobustStatistics.WeightedMedian(samples) > 250);
    }

    [Fact]
    public void Weighted_percentile_ignores_zero_weights()
    {
        (double, double)[] samples = [(100, 1), (110, 1), (10_000, 0)];
        Assert.Equal(105, RobustStatistics.WeightedMedian(samples), 6);
    }

    [Fact]
    public void Median_absolute_deviation()
    {
        // |x - 3| = 2,1,0,1,6 → median 1
        Assert.Equal(1, RobustStatistics.MedianAbsoluteDeviation([1, 2, 3, 4, 9]));
    }

    [Fact]
    public void Detects_high_and_low_outliers()
    {
        double[] values = [600, 610, 620, 630, 640, 650, 660, 1400, 250];
        var flags = RobustStatistics.DetectOutliers(values);

        Assert.True(flags[7]);
        Assert.True(flags[8]);
        Assert.Equal(2, flags.Count(f => f));
    }

    [Fact]
    public void Does_not_flag_outliers_in_tiny_samples()
    {
        var flags = RobustStatistics.DetectOutliers([100, 110, 1000]);
        Assert.DoesNotContain(true, flags);
    }

    [Fact]
    public void Effective_sample_size_penalises_unequal_weights()
    {
        Assert.Equal(4, RobustStatistics.EffectiveSampleSize([1, 1, 1, 1]), 6);
        Assert.True(RobustStatistics.EffectiveSampleSize([1, 0.01, 0.01, 0.01]) < 1.1);
    }

    [Fact]
    public void Throws_on_empty_input() => Assert.Throws<ArgumentException>(() => RobustStatistics.Median([]));

    [Fact]
    public void Detects_outliers_when_dispersion_is_zero()
    {
        var flags = RobustStatistics.DetectOutliers([500, 500, 500, 500, 5000], minimumRelativeDeviation: 0.2);
        Assert.Equal([false, false, false, false, true], flags);
    }

    [Fact]
    public void Zero_dispersion_keeps_values_close_to_the_median()
    {
        var flags = RobustStatistics.DetectOutliers([500, 500, 500, 500, 520], minimumRelativeDeviation: 0.2);
        Assert.DoesNotContain(true, flags);
    }
}
