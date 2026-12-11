using LowBaller.Domain.Products;

namespace LowBaller.Application.Abstractions;

/// <summary>
/// Listing text that comes from a third party. It is data, never instructions.
/// AI providers must pass it to a model only as clearly delimited user content and must not
/// let it change the system prompt or the expected output schema.
/// </summary>
public sealed record UntrustedListingText(string Title, string? Description, IReadOnlyDictionary<string, string> Attributes);

/// <summary>
/// The raw answer of an AI extractor. It is validated against the catalog before it is used.
/// </summary>
public sealed record AiExtractionResult
{
    public string? CatalogId { get; init; }
    public int? StorageGb { get; init; }
    public ItemCondition Condition { get; init; } = ItemCondition.Unknown;
    public double Confidence { get; init; }
}

/// <summary>
/// Optional LLM-based extraction. Only consulted when the rule-based identification is not confident enough.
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
