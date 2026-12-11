using LowBaller.Application.Pricing;
using LowBaller.Domain.Valuation;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Pricing;

public sealed class PricingTests
{
    private readonly PriceRatingClassifier _classifier = new(Options.Create(new PriceRatingOptions()));

    private static ValuationResult Valuation(decimal estimate, int confidence = 80, ValuationStatus status = ValuationStatus.Estimated) => new()
    {
        Status = status,
        EstimatedMarketValue = status == ValuationStatus.Estimated ? estimate : null,
        LowerMarketValue = status == ValuationStatus.Estimated ? estimate * 0.9m : null,
        UpperMarketValue = status == ValuationStatus.Estimated ? estimate * 1.1m : null,
        ConfidenceScore = confidence,
        SampleSize = 10,
        SoldSampleSize = 5,
        ActiveListingSampleSize = 5,
        ComparableListings = [],
        ValuationTimestamp = DateTimeOffset.UnixEpoch,
        ValuationMethod = "test",
        DataSources = [],
        ValuationWarnings = [],
        IsSimulated = false,
    };

    [Fact]
    public void Computes_deviation_like_specification_example() =>
        Assert.Equal(7.7, _classifier.ComputeDeviationPercent(140, 130));

    [Theory]
    [InlineData(60, PriceRating.ExceptionallyCheap)]
    [InlineData(85, PriceRating.Cheap)]
    [InlineData(100, PriceRating.MarketPrice)]
    [InlineData(109, PriceRating.MarketPrice)]
    [InlineData(115, PriceRating.SlightlyOverpriced)]
    [InlineData(140, PriceRating.HeavilyOverpriced)]
    public void Classifies_by_configurable_thresholds(decimal asking, PriceRating expected) =>
        Assert.Equal(expected, _classifier.Classify(asking, Valuation(100)));

    [Fact]
    public void Uncertain_bargains_are_not_exceptional() =>
        Assert.Equal(PriceRating.Cheap, _classifier.Classify(50, Valuation(100, confidence: 45)));

    [Fact]
    public void Low_confidence_yields_insufficient_data() =>
        Assert.Equal(PriceRating.InsufficientData, _classifier.Classify(100, Valuation(100, confidence: 20)));

    [Fact]
    public void Missing_price_yields_insufficient_data() =>
        Assert.Equal(PriceRating.InsufficientData, _classifier.Classify(null, Valuation(100)));

    [Fact]
    public void Custom_thresholds_are_respected()
    {
        var strict = new PriceRatingClassifier(Options.Create(new PriceRatingOptions { MarketPriceMaxDeviation = 3 }));
        Assert.Equal(PriceRating.SlightlyOverpriced, strict.Classify(105, Valuation(100)));
    }

    [Fact]
    public void Negotiation_recommendations_are_ordered()
    {
        var recommendation = new NegotiationService().Recommend(700, Valuation(650))!;

        Assert.True(recommendation.AggressiveOffer <= recommendation.RecommendedOffer);
        Assert.True(recommendation.RecommendedOffer <= recommendation.FairPrice);
        Assert.True(recommendation.FairPrice <= recommendation.MaximumEconomicPrice);
        Assert.Equal(650, recommendation.EstimatedResaleValue);
    }

    [Fact]
    public void No_recommendation_without_estimate() =>
        Assert.Null(new NegotiationService().Recommend(100, Valuation(0, status: ValuationStatus.InsufficientData)));
}
