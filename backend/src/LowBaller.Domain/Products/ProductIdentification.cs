namespace LowBaller.Domain.Products;

/// <summary>
/// How a product was identified. Used for transparency in the UI.
/// </summary>
public enum IdentificationMethod
{
    None,
    CatalogExact,
    CatalogFuzzy,
    StructuredAttributes,
    Llm,
}

/// <summary>
/// Structured product information derived from an unstructured listing.
/// </summary>
public sealed record ProductIdentification
{
    public static ProductIdentification Unidentified(IReadOnlyList<string> notes) => new()
    {
        IsIdentified = false,
        Confidence = 0,
        Method = IdentificationMethod.None,
        Notes = notes,
    };

    public bool IsIdentified { get; init; }

    /// <summary>Catalog id of the matched product (e.g. "apple-iphone-15-pro").</summary>
    public string? CatalogId { get; init; }

    public ProductCategory Category { get; init; } = ProductCategory.Unknown;
    public string? Manufacturer { get; init; }
    public string? ProductFamily { get; init; }
    public string? Model { get; init; }
    public string? ModelNumber { get; init; }
    public string? Generation { get; init; }

    /// <summary>Storage in GB (phones, tablets, laptops, consoles) or VRAM for graphics cards.</summary>
    public int? StorageGb { get; init; }

    public string? Color { get; init; }
    public int? BatteryHealthPercent { get; init; }
    public ItemCondition Condition { get; init; } = ItemCondition.Unknown;
    public bool? OriginalPackaging { get; init; }
    public bool HasWarranty { get; init; }
    public bool HasInvoice { get; init; }
    public IReadOnlyList<string> Accessories { get; init; } = [];
    public IReadOnlyList<string> Defects { get; init; } = [];

    /// <summary>True when the listing appears to sell only an accessory or spare part.</summary>
    public bool IsAccessoryOnly { get; init; }

    /// <summary>True when the listing appears to contain several products.</summary>
    public bool HasMultipleProducts { get; init; }

    /// <summary>Identification confidence between 0 and 1.</summary>
    public double Confidence { get; init; }

    public IdentificationMethod Method { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// A stable key describing the product variant, independent of the individual listing.
    /// Market data is cached and fetched per key so that identical products are queried once.
    /// </summary>
    public string? VariantKey => CatalogId is null
        ? null
        : StorageGb is null ? CatalogId : $"{CatalogId}:{StorageGb}gb";
}
