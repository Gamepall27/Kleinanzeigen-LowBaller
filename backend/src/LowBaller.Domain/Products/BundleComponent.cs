namespace LowBaller.Domain.Products;

public enum BundleComponentKind
{
    /// <summary>A product of its own (e.g. a racing wheel, a second console, a named game).</summary>
    Product,

    /// <summary>An accessory of the main product (e.g. extra controllers).</summary>
    Accessory,

    /// <summary>Games or media. Valued only when named.</summary>
    Game,

    /// <summary>Too vague to value ("Spiele", "Zubehör").</summary>
    Unspecified,
}

/// <summary>
/// A part of a combination offer that is sold in addition to the main product, e.g. "2 Controller" or
/// "TMX Lenkrad" in "Xbox Series X + TMX Lenkrad + 2 Controller + Spiele".
/// </summary>
public sealed record BundleComponent
{
    public required string Name { get; init; }

    /// <summary>Search phrase for comparable offers; null when the part is too vague to value.</summary>
    public string? SearchQuery { get; init; }

    public int Quantity { get; init; } = 1;

    public required BundleComponentKind Kind { get; init; }

    public bool CanBeValued => Kind != BundleComponentKind.Unspecified && !string.IsNullOrWhiteSpace(SearchQuery);
}
