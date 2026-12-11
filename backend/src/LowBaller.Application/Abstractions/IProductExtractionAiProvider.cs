using LowBaller.Domain.Products;

namespace LowBaller.Application.Abstractions;

/// <summary>
/// Listing text that comes from a third party. It is data, never instructions.
/// AI providers must pass it to a model only as clearly delimited user content and must not
/// let it change the system prompt or the expected output schema.
/// </summary>
public sealed record UntrustedListingText(string Title, string? Description, IReadOnlyDictionary<string, string> Attributes);

/// <summary>
/// The raw answer of an AI extractor. A catalog id is validated against the catalog before it is used.
/// Without a catalog id, the free fields describe a product outside the catalog ("dynamic product").
/// </summary>
public sealed record AiExtractionResult
{
    /// <summary>False when the listing does not offer a concrete, valuable product (service, wanted ad, unclear).</summary>
    public bool IsProduct { get; init; } = true;

    public string? CatalogId { get; init; }
    public ProductCategory Category { get; init; } = ProductCategory.Unknown;
    public string? Manufacturer { get; init; }
    public string? Model { get; init; }

    /// <summary>Short search phrase that finds the same product on marketplaces (e.g. "Dyson V11 Absolute").</summary>
    public string? SearchQuery { get; init; }

    public int? StorageGb { get; init; }
    public ItemCondition Condition { get; init; } = ItemCondition.Unknown;
    public bool IsAccessoryOnly { get; init; }
    public double Confidence { get; init; }

    /// <summary>Special edition of the main product (e.g. "Halo Edition").</summary>
    public string? Edition { get; init; }

    /// <summary>Further parts of a combination offer, sold in addition to the main product.</summary>
    public IReadOnlyList<BundleComponent> BundleItems { get; init; } = [];
}

/// <summary>
/// Optional LLM-based extraction. Only consulted when the rule-based identification is not confident enough.
/// It may pick a catalog product or describe a product outside the catalog.
/// Implementations can target hosted APIs or local models.
/// </summary>
public interface IProductExtractionAiProvider
{
    string Name { get; }

    bool IsEnabled { get; }

    Task<AiExtractionResult?> ExtractAsync(
        UntrustedListingText listing,
        IReadOnlyList<CatalogProduct> candidates,
        CancellationToken cancellationToken);
}
