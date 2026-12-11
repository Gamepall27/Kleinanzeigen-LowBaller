using LowBaller.Domain.Products;

namespace LowBaller.Application.Abstractions;

/// <summary>
/// A product of the reference catalog used for rule-based identification.
/// </summary>
public sealed record CatalogProduct
{
    public required string Id { get; init; }
    public required ProductCategory Category { get; init; }
    public required string Manufacturer { get; init; }
    public required string Family { get; init; }
    public required string Model { get; init; }
    public string? Generation { get; init; }

    /// <summary>Alternative spellings. Matched after normalisation.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>Manufacturer model numbers (e.g. "SM-S921B").</summary>
    public IReadOnlyList<string> ModelNumbers { get; init; } = [];

    /// <summary>Storage (or VRAM) variants in GB. Empty when the product has no storage variants.</summary>
    public IReadOnlyList<int> StorageOptionsGb { get; init; } = [];

    /// <summary>
    /// Anchor price used ONLY by the simulation provider to generate reproducible test data.
    /// It is not a market price and must never be shown as one.
    /// </summary>
    public decimal SimulationAnchorPriceEur { get; init; }

    /// <summary>Simulation-only price multiplier per storage doubling.</summary>
    public double SimulationStorageStepFactor { get; init; } = 1.1;

    public int? BaseStorageGb => StorageOptionsGb.Count == 0 ? null : StorageOptionsGb.Min();
}

public interface IProductCatalog
{
    IReadOnlyList<CatalogProduct> Products { get; }

    CatalogProduct? FindById(string id);
}
