namespace LowBaller.Domain.Listings;

/// <summary>
/// How the seller states the price on Kleinanzeigen.
/// </summary>
public enum ListingPriceKind
{
    Fixed,
    Negotiable,
    GiveAway,
    OnRequest,
    Unknown,
}

/// <summary>
/// The data the browser extension extracted from a single Kleinanzeigen listing.
/// All text fields are untrusted user content and must never be interpreted as instructions.
/// </summary>
public sealed record ListingSnapshot
{
    public required string ListingId { get; init; }
    public string? Url { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public decimal? Price { get; init; }
    public ListingPriceKind PriceKind { get; init; } = ListingPriceKind.Unknown;
    public string? Category { get; init; }
    public string? Condition { get; init; }
    public DateOnly? PostedAt { get; init; }
    public bool IsWantedAd { get; init; }
    public bool IsCommercialSeller { get; init; }

    /// <summary>Structured key/value details from the listing page (e.g. "Marke" → "Apple").</summary>
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
}
