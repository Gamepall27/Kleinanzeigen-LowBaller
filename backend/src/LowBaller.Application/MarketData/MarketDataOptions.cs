namespace LowBaller.Application.MarketData;

public sealed class MarketDataOptions
{
    public const string SectionName = "MarketData";

    /// <summary>How long aggregated comparables per product variant are cached.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromHours(6);

    /// <summary>Timeout per provider call.</summary>
    public TimeSpan ProviderTimeout { get; set; } = TimeSpan.FromSeconds(8);
}
