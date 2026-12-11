using LowBaller.Application.Valuation;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Domain.Valuation;
using LowBaller.UnitTests.Support;

namespace LowBaller.UnitTests.Valuation;

public sealed class MarketValuationServiceTests
{
    private static readonly string[] Sources = ["Test"];
    private readonly MarketValuationService _service = TestData.CreateValuationService();

    private static List<ComparableListing> CleanSample() =>
    [
        TestData.Comparable(600), TestData.Comparable(620), TestData.Comparable(640), TestData.Comparable(650),
        TestData.Comparable(660), TestData.Comparable(680), TestData.Comparable(700),
        TestData.Comparable(690, PricePointType.ActiveListing), TestData.Comparable(720, PricePointType.ActiveListing),
        TestData.Comparable(710, PricePointType.ActiveListing), TestData.Comparable(700, PricePointType.ActiveListing),
    ];

    [Fact]
    public void Estimates_value_and_range_from_clean_sample()
    {
        var result = _service.Valuate(TestData.Target(), CleanSample(), Sources);

        Assert.Equal(ValuationStatus.Estimated, result.Status);
        Assert.InRange(result.EstimatedMarketValue!.Value, 620, 680);
        Assert.True(result.LowerMarketValue < result.EstimatedMarketValue);
        Assert.True(result.UpperMarketValue > result.EstimatedMarketValue);
        Assert.Equal(11, result.SampleSize);
        Assert.Equal(7, result.SoldSampleSize);
        Assert.Equal(4, result.ActiveListingSampleSize);
        Assert.InRange(result.ConfidenceScore, 1, 100);
        Assert.Equal(MarketValuationService.MethodDescription, result.ValuationMethod);
        Assert.Equal(Sources, result.DataSources);
        Assert.False(result.IsSimulated);
    }

    [Fact]
    public void Removes_outliers()
    {
        var sample = CleanSample();
        sample.Add(TestData.Comparable(2000));
        sample.Add(TestData.Comparable(150));

        var result = _service.Valuate(TestData.Target(), sample, Sources);

        Assert.Equal(2, result.Statistics!.OutliersRemoved);
        Assert.Equal(2, result.ComparableListings.Count(c => c.IsOutlier));
        Assert.InRange(result.EstimatedMarketValue!.Value, 620, 680);
    }

    [Fact]
    public void Excludes_accessories_defects_other_models_storage_duplicates_and_new_prices()
    {
        var sample = CleanSample();
        sample.Add(TestData.Comparable(20, accessory: true));
        sample.Add(TestData.Comparable(250, defective: true));
        sample.Add(TestData.Comparable(400, catalogId: "apple-iphone-13"));
        sample.Add(TestData.Comparable(900, storage: 1024));
        sample.Add(TestData.Comparable(1200, PricePointType.New));
        sample.Add(sample[0]);
        sample.Add(TestData.Comparable(3, id: "cheap"));

        var result = _service.Valuate(TestData.Target(), sample, Sources);
        var reasons = result.ComparableListings.Where(c => c.ExclusionReason is not null).Select(c => c.ExclusionReason).ToArray();

        Assert.Contains("Nur Zubehör", reasons);
        Assert.Contains("Defektes Gerät", reasons);
        Assert.Contains("Anderes Modell", reasons);
        Assert.Contains("Andere Speicherkonfiguration", reasons);
        Assert.Contains("Neupreis (nur Referenz)", reasons);
        Assert.Contains("Duplikat (gleiche Quelle und ID)", reasons);
        Assert.Contains("Unrealistischer Preis", reasons);
        Assert.Equal(11, result.SampleSize);
    }

    [Fact]
    public void Weights_sold_prices_higher_than_asking_prices()
    {
        List<ComparableListing> sample =
        [
            TestData.Comparable(500), TestData.Comparable(510), TestData.Comparable(505), TestData.Comparable(495),
            TestData.Comparable(800, PricePointType.ActiveListing), TestData.Comparable(810, PricePointType.ActiveListing),
            TestData.Comparable(790, PricePointType.ActiveListing), TestData.Comparable(805, PricePointType.ActiveListing),
        ];

        var result = _service.Valuate(TestData.Target(), sample, Sources);
        var unweightedMidpoint = (500 + (800 * 0.92)) / 2.0;

        Assert.True((double)result.EstimatedMarketValue!.Value < unweightedMidpoint);
    }

    [Fact]
    public void Recent_prices_weigh_more_than_old_prices()
    {
        List<ComparableListing> sample =
        [
            TestData.Comparable(500, ageDays: 1), TestData.Comparable(505, ageDays: 2), TestData.Comparable(510, ageDays: 3),
            TestData.Comparable(700, ageDays: 150), TestData.Comparable(705, ageDays: 150), TestData.Comparable(710, ageDays: 160),
        ];

        var result = _service.Valuate(TestData.Target(), sample, Sources);
        Assert.True(result.EstimatedMarketValue < 560);
    }

    [Fact]
    public void Refuses_estimate_with_insufficient_data()
    {
        var result = _service.Valuate(TestData.Target(), [TestData.Comparable(600), TestData.Comparable(610)], Sources);

        Assert.Equal(ValuationStatus.InsufficientData, result.Status);
        Assert.Null(result.EstimatedMarketValue);
        Assert.Equal(0, result.ConfidenceScore);
        Assert.NotEmpty(result.ValuationWarnings);
    }

    [Fact]
    public void Refuses_estimate_when_identification_is_uncertain()
    {
        var result = _service.Valuate(TestData.Target(confidence: 0.3), CleanSample(), Sources);
        Assert.Equal(ValuationStatus.InsufficientData, result.Status);
    }

    [Fact]
    public void Adjusts_for_condition()
    {
        var veryGood = _service.Valuate(TestData.Target(condition: ItemCondition.VeryGood), CleanSample(), Sources);
        var acceptable = _service.Valuate(TestData.Target(condition: ItemCondition.Acceptable), CleanSample(), Sources);

        Assert.True(acceptable.EstimatedMarketValue < veryGood.EstimatedMarketValue);
    }

    [Fact]
    public void Caps_confidence_for_defective_devices()
    {
        var result = _service.Valuate(TestData.Target(condition: ItemCondition.Defective), CleanSample(), Sources);

        Assert.True(result.ConfidenceScore <= 40);
        Assert.Contains(result.ValuationWarnings, w => w.StartsWith("Defektes Gerät", StringComparison.Ordinal));
    }

    [Fact]
    public void Confidence_drops_with_high_dispersion()
    {
        List<ComparableListing> scattered =
        [
            TestData.Comparable(300), TestData.Comparable(450), TestData.Comparable(600), TestData.Comparable(750),
            TestData.Comparable(900), TestData.Comparable(500), TestData.Comparable(800), TestData.Comparable(650),
            TestData.Comparable(400), TestData.Comparable(700), TestData.Comparable(550),
        ];

        var tight = _service.Valuate(TestData.Target(), CleanSample(), Sources);
        var loose = _service.Valuate(TestData.Target(), scattered, Sources);

        Assert.True(loose.ConfidenceScore < tight.ConfidenceScore);
    }

    [Fact]
    public void Confidence_breakdown_is_transparent()
    {
        var result = _service.Valuate(TestData.Target(), CleanSample(), Sources);

        Assert.Equal(6, result.ConfidenceBreakdown.Count);
        Assert.All(result.ConfidenceBreakdown, c => Assert.InRange(c.Value, 0, 1));
    }

    [Fact]
    public void Flags_simulated_data()
    {
        var sample = CleanSample().Select(c => c with { IsSimulated = true }).ToList();
        var result = _service.Valuate(TestData.Target(), sample, Sources);

        Assert.True(result.IsSimulated);
        Assert.Contains(result.ValuationWarnings, w => w.StartsWith("Simulierte", StringComparison.Ordinal));
    }

    [Fact]
    public void Warns_when_only_asking_prices_exist()
    {
        var sample = CleanSample().Select(c => c with { PriceType = PricePointType.ActiveListing }).ToList();
        var result = _service.Valuate(TestData.Target(), sample, Sources);

        Assert.Equal(0, result.SoldSampleSize);
        Assert.Contains(result.ValuationWarnings, w => w.StartsWith("Keine tatsächlichen Verkaufspreise", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(42.4, 42)]
    [InlineData(651.0, 650)]
    [InlineData(653.0, 655)]
    public void Rounds_prices_without_false_precision(double input, decimal expected) =>
        Assert.Equal(expected, MarketValuationService.RoundPrice(input));
}
