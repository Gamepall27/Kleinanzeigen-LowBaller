using LowBaller.Domain.Products;

namespace LowBaller.Domain.MarketData;

/// <summary>
/// A request for comparable market data for one product variant.
/// Listing-specific data (asking price, description, seller) is intentionally not part of it.
/// </summary>
public sealed record MarketDataQuery
{
    public required string CatalogId { get; init; }
    public required string VariantKey { get; init; }
    public required ProductCategory Category { get; init; }
    public required string Manufacturer { get; init; }
    public required string Model { get; init; }
    public int? StorageGb { get; init; }

    /// <summary>Free-text search phrase for text-based providers (eBay, web search).</summary>
    public required string SearchQuery { get; init; }

    /// <summary>True when the product is not part of the reference catalog.</summary>
    public bool IsDynamicProduct { get; init; }

    /// <summary>
    /// True when the searched product is itself an accessory or peripheral (e.g. a controller). Comparable titles
    /// with the same accessory words are then the product, not accessories of it.
    /// </summary>
    public bool IsAccessory { get; init; }
}

public sealed record MarketDataResult
{
    public required string ProviderName { get; init; }
    public required IReadOnlyList<ComparableListing> Listings { get; init; }
    public bool IsSimulated { get; init; }
    public string? Error { get; init; }
}
