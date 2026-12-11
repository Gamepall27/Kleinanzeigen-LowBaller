namespace LowBaller.Application.MarketData;

public sealed class MarketDataOptions
{
    public const string SectionName = "MarketData";

    /// <summary>How long aggregated comparables per product variant are cached.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromHours(6);

    /// <summary>Timeout per provider call. AI web research with several searches can take a minute.</summary>
    public TimeSpan ProviderTimeout { get; set; } = TimeSpan.FromSeconds(90);
}
