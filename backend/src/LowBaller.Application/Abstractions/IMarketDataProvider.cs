using LowBaller.Domain.MarketData;

namespace LowBaller.Application.Abstractions;

/// <summary>
/// A source of comparable market prices. Implementations must only use documented, authorised interfaces.
/// </summary>
public interface IMarketDataProvider
{
    /// <summary>Unique, stable provider name used for configuration and attribution.</summary>
    string Name { get; }

    /// <summary>True when the provider delivers simulated data that must be labelled as such.</summary>
    bool IsSimulated { get; }

    /// <summary>False when the provider is disabled by configuration or lacks credentials.</summary>
    bool IsEnabled { get; }

    /// <summary>
    /// True when the provider can search by free text and therefore handle products outside the reference catalog.
    /// </summary>
    bool SupportsDynamicProducts => false;

    /// <summary>
    /// Overall time budget for one call, or null for the configured default. Providers that queue for a shared
    /// rate limit return a larger budget and time their actual requests themselves.
    /// </summary>
    TimeSpan? Timeout => null;

    Task<MarketDataResult> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken);
}
