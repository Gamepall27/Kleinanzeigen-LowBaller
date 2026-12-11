using LowBaller.Application.Abstractions;
using LowBaller.Application.Caching;
using LowBaller.Application.MarketData;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Infrastructure.Caching;
using LowBaller.Infrastructure.MarketData;
using LowBaller.UnitTests.Support;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.MarketData;

public sealed class MarketDataTests
{
    private static readonly MarketDataQuery Query = new()
    {
        CatalogId = "apple-iphone-15-pro",
        VariantKey = "apple-iphone-15-pro:256gb",
        Category = ProductCategory.Smartphone,
        Manufacturer = "Apple",
        Model = "iPhone 15 Pro",
        StorageGb = 256,
        SearchQuery = "Apple iPhone 15 Pro",
    };

    private static MockMarketDataProvider CreateMock(bool enabled = true) =>
        new(TestData.Catalog, Options.Create(new MockMarketDataOptions { Enabled = enabled }), new FixedTimeProvider(TestData.Now));

    private static ICacheService CreateCache() =>
        new DistributedCacheService(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
            NullLogger<DistributedCacheService>.Instance);

    private static MarketDataAggregationService CreateAggregation(ICacheService cache, params IMarketDataProvider[] providers) =>
        new(providers, cache, Options.Create(new MarketDataOptions()), new FixedTimeProvider(TestData.Now), NullLogger<MarketDataAggregationService>.Instance);

    [Fact]
    public async Task Mock_data_is_reproducible()
    {
        var first = await CreateMock().GetComparablesAsync(Query, CancellationToken.None);
        var second = await CreateMock().GetComparablesAsync(Query, CancellationToken.None);

        Assert.Equal(first.Listings.Select(l => (l.ExternalId, l.Price)), second.Listings.Select(l => (l.ExternalId, l.Price)));
    }

    [Fact]
    public async Task Mock_data_is_clearly_labelled_and_has_no_fake_links()
    {
        var result = await CreateMock().GetComparablesAsync(Query, CancellationToken.None);

        Assert.True(result.IsSimulated);
        Assert.All(result.Listings, listing =>
        {
            Assert.True(listing.IsSimulated);
            Assert.Null(listing.Url);
            Assert.StartsWith("[SIMULIERT]", listing.Title, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Mock_data_contains_dirty_data_points()
    {
        var result = await CreateMock().GetComparablesAsync(Query, CancellationToken.None);

        Assert.Contains(result.Listings, l => l.IsAccessoryOnly);
        Assert.Contains(result.Listings, l => l.IsDefective);
        Assert.Contains(result.Listings, l => l.PriceType == PricePointType.New);
        Assert.Contains(result.Listings, l => l.StorageGb != 256);
        Assert.Contains(result.Listings.GroupBy(l => l.ExternalId), g => g.Count() > 1);
    }

    [Fact]
    public async Task Aggregation_caches_per_variant()
    {
        var counting = new CountingProvider(CreateMock());
        var service = CreateAggregation(CreateCache(), counting);

        await service.GetComparablesAsync(Query, CancellationToken.None);
        await service.GetComparablesAsync(Query, CancellationToken.None);

        Assert.Equal(1, counting.Calls);
    }

    [Fact]
    public async Task Aggregation_deduplicates_concurrent_requests()
    {
        var counting = new CountingProvider(CreateMock(), delay: TimeSpan.FromMilliseconds(100));
        var service = CreateAggregation(CreateCache(), counting);
        var query = Query with { VariantKey = "apple-iphone-15-pro:concurrent" };

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => service.GetComparablesAsync(query, CancellationToken.None)));

        Assert.Equal(1, counting.Calls);
    }

    [Fact]
    public async Task Aggregation_survives_failing_provider()
    {
        var service = CreateAggregation(CreateCache(), CreateMock(), new FailingProvider());
        var result = await service.GetComparablesAsync(Query with { VariantKey = "failing" }, CancellationToken.None);

        Assert.NotEmpty(result.Listings);
        Assert.Contains(result.Warnings, w => w.Contains("Kaputt", StringComparison.Ordinal));
        Assert.Contains("Simulation (simuliert)", result.DataSources);
    }

    [Fact]
    public async Task Aggregation_skips_disabled_providers()
    {
        var service = CreateAggregation(CreateCache(), CreateMock(enabled: false));
        var result = await service.GetComparablesAsync(Query with { VariantKey = "disabled" }, CancellationToken.None);

        Assert.Empty(result.Listings);
        Assert.Contains("Keine Marktdatenquelle aktiviert.", result.Warnings);
    }

    [Fact]
    public async Task Cache_failures_are_treated_as_misses()
    {
        var cache = new DistributedCacheService(new BrokenCache(), NullLogger<DistributedCacheService>.Instance);

        Assert.Null(await cache.GetAsync<string>("key", CancellationToken.None));
        await cache.SetAsync("key", "value", TimeSpan.FromMinutes(1), CancellationToken.None);
    }

    private sealed class CountingProvider(IMarketDataProvider inner, TimeSpan? delay = null) : IMarketDataProvider
    {
        private int _calls;

        public int Calls => _calls;

        public string Name => inner.Name;

        public bool IsSimulated => inner.IsSimulated;

        public bool IsEnabled => true;

        public async Task<MarketDataResult> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            if (delay is { } wait)
            {
                await Task.Delay(wait, cancellationToken);
            }

            return await inner.GetComparablesAsync(query, cancellationToken);
        }
    }

    private sealed class FailingProvider : IMarketDataProvider
    {
        public string Name => "Kaputt";

        public bool IsSimulated => false;

        public bool IsEnabled => true;

        public Task<MarketDataResult> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken) =>
            throw new HttpRequestException("quota exhausted");
    }

    private sealed class BrokenCache : IDistributedCache
    {
        public byte[]? Get(string key) => throw new InvalidOperationException();

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw new InvalidOperationException();

        public void Refresh(string key) => throw new InvalidOperationException();

        public Task RefreshAsync(string key, CancellationToken token = default) => throw new InvalidOperationException();

        public void Remove(string key) => throw new InvalidOperationException();

        public Task RemoveAsync(string key, CancellationToken token = default) => throw new InvalidOperationException();

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new InvalidOperationException();

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
            throw new InvalidOperationException();
    }
}
