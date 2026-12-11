using System.Collections.Concurrent;
using LowBaller.Application.Abstractions;
using LowBaller.Application.Caching;
using LowBaller.Domain.MarketData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LowBaller.Application.MarketData;

public sealed record AggregatedMarketData
{
    public required string VariantKey { get; init; }
    public required IReadOnlyList<ComparableListing> Listings { get; init; }
    public required IReadOnlyList<string> DataSources { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
    public required bool IsSimulated { get; init; }
    public required DateTimeOffset RetrievedAt { get; init; }
}

public interface IMarketDataAggregationService
{
    /// <summary>True when at least one enabled provider can search for products outside the catalog.</summary>
    bool SupportsDynamicProducts { get; }

    Task<AggregatedMarketData> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// Queries all enabled providers in parallel, caches the combined result per product variant and
/// de-duplicates concurrent requests for the same variant, so identical products are fetched once.
/// Listing-specific adjustments happen later in the valuation, never here.
/// </summary>
public sealed class MarketDataAggregationService(
    IEnumerable<IMarketDataProvider> providers,
    ICacheService cache,
    IOptions<MarketDataOptions> options,
    TimeProvider timeProvider,
    ILogger<MarketDataAggregationService> logger) : IMarketDataAggregationService
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<AggregatedMarketData>>> InFlight = new();
    private readonly IReadOnlyList<IMarketDataProvider> _providers = providers.ToArray();
    private readonly MarketDataOptions _options = options.Value;

    public bool SupportsDynamicProducts => _providers.Any(provider => provider.IsEnabled && provider.SupportsDynamicProducts);

    public async Task<AggregatedMarketData> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var cacheKey = $"market-data:v2:{query.VariantKey}";

        var cached = await cache.GetAsync<AggregatedMarketData>(cacheKey, cancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            return cached;
        }

        var lazy = InFlight.GetOrAdd(cacheKey, _ => new Lazy<Task<AggregatedMarketData>>(() => FetchAndCacheAsync(query, cacheKey)));
        try
        {
            return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            InFlight.TryRemove(new KeyValuePair<string, Lazy<Task<AggregatedMarketData>>>(cacheKey, lazy));
        }
    }

    private async Task<AggregatedMarketData> FetchAndCacheAsync(MarketDataQuery query, string cacheKey)
    {
        // Not bound to a single caller's token: other callers may be waiting for the same result.
        using var cts = new CancellationTokenSource(_options.ProviderTimeout);
        // Catalog-bound providers (e.g. the simulator) cannot serve products outside the catalog.
        var enabled = _providers
            .Where(provider => provider.IsEnabled && (!query.IsDynamicProduct || provider.SupportsDynamicProducts))
            .ToArray();
        var warnings = new List<string>();

        if (enabled.Length == 0)
        {
            warnings.Add("Keine Marktdatenquelle aktiviert.");
        }

        var results = await Task.WhenAll(enabled.Select(provider => CallProviderAsync(provider, query, cts.Token))).ConfigureAwait(false);

        var listings = new List<ComparableListing>();
        var sources = new List<string>();
        foreach (var result in results)
        {
            if (result.Error is not null)
            {
                warnings.Add($"Quelle {result.ProviderName} nicht verfügbar: {result.Error}");
                continue;
            }

            listings.AddRange(result.Listings);
            sources.Add(result.IsSimulated ? $"{result.ProviderName} (simuliert)" : result.ProviderName);
        }

        var aggregated = new AggregatedMarketData
        {
            VariantKey = query.VariantKey,
            Listings = listings,
            DataSources = sources,
            Warnings = warnings,
            IsSimulated = results.Any(r => r.IsSimulated && r.Error is null),
            RetrievedAt = timeProvider.GetUtcNow(),
        };

        // Only cache complete results, so a temporarily failing provider is retried on the next request.
        if (results.All(r => r.Error is null) && enabled.Length > 0)
        {
            await cache.SetAsync(cacheKey, aggregated, _options.CacheDuration, CancellationToken.None).ConfigureAwait(false);
        }

        return aggregated;
    }

    private async Task<MarketDataResult> CallProviderAsync(IMarketDataProvider provider, MarketDataQuery query, CancellationToken cancellationToken)
    {
        try
        {
            return await provider.GetComparablesAsync(query, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Market data provider {Provider} timed out for {VariantKey}", provider.Name, query.VariantKey);
            return new MarketDataResult { ProviderName = provider.Name, Listings = [], Error = "Zeitüberschreitung", IsSimulated = provider.IsSimulated };
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Market data provider {Provider} failed for {VariantKey}", provider.Name, query.VariantKey);
            return new MarketDataResult { ProviderName = provider.Name, Listings = [], Error = "Fehler beim Abruf", IsSimulated = provider.IsSimulated };
        }
    }
}
