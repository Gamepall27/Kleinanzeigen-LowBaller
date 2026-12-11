using LowBaller.Application.Analysis;
using LowBaller.Application.MarketData;
using LowBaller.Application.Pricing;
using LowBaller.Domain.Listings;
using LowBaller.Domain.Valuation;
using LowBaller.Infrastructure.Caching;
using LowBaller.Infrastructure.MarketData;
using LowBaller.UnitTests.Support;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Valuation;

public sealed class ListingAnalysisServiceTests
{
    private static ListingAnalysisService CreateService()
    {
        var time = new FixedTimeProvider(TestData.Now);
        var cache = new DistributedCacheService(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), NullLogger<DistributedCacheService>.Instance);
        var mock = new MockMarketDataProvider(TestData.Catalog, Options.Create(new MockMarketDataOptions { Enabled = true }), time);
        var aggregation = new MarketDataAggregationService([mock], cache, Options.Create(new MarketDataOptions()), time, NullLogger<MarketDataAggregationService>.Instance);
        return new ListingAnalysisService(
            TestData.CreateIdentificationService(),
            aggregation,
            TestData.CreateValuationService(),
            new PriceRatingClassifier(Options.Create(new PriceRatingOptions())),
            new NegotiationService(),
            time);
    }

    [Fact]
    public async Task Analyzes_listing_end_to_end_with_simulated_data()
    {
        var result = await CreateService().AnalyzeAsync(TestData.Listing("iPhone 15 Pro 256GB sehr guter Zustand", price: 650), CancellationToken.None);

        Assert.Equal(AnalysisStatus.Analyzed, result.Status);
        Assert.True(result.IsSimulated);
        Assert.NotNull(result.Valuation?.EstimatedMarketValue);
        Assert.NotNull(result.PriceDeviationPercent);
        Assert.NotEqual(PriceRating.InsufficientData, result.Rating);
        Assert.NotNull(result.Negotiation);
        Assert.Contains(result.Explanation, line => line.Contains("simuliert", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Suche iPhone 15 Pro", AnalysisStatus.NotApplicable)]
    [InlineData("Hülle für iPhone 15 Pro", AnalysisStatus.NotApplicable)]
    [InlineData("iPhone Reparatur Display Akku", AnalysisStatus.NotApplicable)]
    [InlineData("Wohnzimmer Sofa", AnalysisStatus.NotIdentified)]
    public async Task Handles_special_listings(string title, AnalysisStatus expected)
    {
        var result = await CreateService().AnalyzeAsync(TestData.Listing(title, price: 100), CancellationToken.None);
        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task Give_away_listings_are_not_rated()
    {
        var listing = TestData.Listing("iPhone 13 128GB") with { PriceKind = ListingPriceKind.GiveAway, Price = 0 };
        var result = await CreateService().AnalyzeAsync(listing, CancellationToken.None);
        Assert.Equal(AnalysisStatus.NotApplicable, result.Status);
    }

    [Fact]
    public async Task Missing_price_still_yields_market_value_without_rating()
    {
        var result = await CreateService().AnalyzeAsync(TestData.Listing("iPhone 13 128GB"), CancellationToken.None);

        Assert.Equal(AnalysisStatus.Analyzed, result.Status);
        Assert.Null(result.PriceDeviationPercent);
        Assert.Equal(PriceRating.InsufficientData, result.Rating);
    }

    [Fact]
    public async Task Defective_devices_list_depreciating_factors()
    {
        var result = await CreateService().AnalyzeAsync(
            TestData.Listing("iPhone 15 Pro 256GB defekt", "Display bleibt schwarz", price: 200),
            CancellationToken.None);

        Assert.Contains(result.DepreciatingFactors, f => f.StartsWith("Defekt", StringComparison.Ordinal));
        Assert.True(result.Valuation!.ConfidenceScore <= 40);
    }

    [Fact]
    public async Task Batch_analysis_returns_one_result_per_listing()
    {
        var listings = Enumerable.Range(0, 10)
            .Select(i => TestData.Listing("iPhone 15 Pro 256GB", price: 600 + i) with { ListingId = $"id{i}" })
            .ToArray();

        var results = await CreateService().AnalyzeBatchAsync(listings, CancellationToken.None);

        Assert.Equal(10, results.Count);
        Assert.Single(results.Select(r => r.Valuation!.EstimatedMarketValue).Distinct());
    }
}
