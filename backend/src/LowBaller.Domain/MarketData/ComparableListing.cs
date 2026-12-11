using LowBaller.Domain.Products;

namespace LowBaller.Domain.MarketData;

/// <summary>
/// The nature of a comparable price. Strictly separated, because they carry different meaning.
/// </summary>
public enum PricePointType
{
    /// <summary>A price that was actually paid (completed sale).</summary>
    Sold,

    /// <summary>The asking price of an active, unsold listing.</summary>
    ActiveListing,

    /// <summary>A used price offered by a commercial dealer.</summary>
    Dealer,

    /// <summary>A new-product retail price.</summary>
    New,

    /// <summary>A professionally refurbished product.</summary>
    Refurbished,
}

public enum SellerType
{
    Unknown,
    Private,
    Commercial,
}

/// <summary>
/// A single comparable data point delivered by a market data provider.
/// </summary>
public sealed record ComparableListing
{
    public required string Source { get; init; }
    public required string ExternalId { get; init; }
    public required string Title { get; init; }
    public required decimal Price { get; init; }
    public decimal? ShippingCost { get; init; }
    public string Currency { get; init; } = "EUR";
    public string? Region { get; init; }
    public required PricePointType PriceType { get; init; }
    public ItemCondition Condition { get; init; } = ItemCondition.Unknown;
    public SellerType SellerType { get; init; } = SellerType.Unknown;
    public required DateTimeOffset ObservedAt { get; init; }

    /// <summary>Link to the original source. Null for simulated data, which has no real source.</summary>
    public Uri? Url { get; init; }

    /// <summary>Catalog id of the product this comparable is about, if known.</summary>
    public string? CatalogId { get; init; }

    public int? StorageGb { get; init; }
    public bool IsAccessoryOnly { get; init; }
    public bool IsDefective { get; init; }

    /// <summary>True when the data point is simulated and must never be presented as a real market price.</summary>
    public bool IsSimulated { get; init; }
}
