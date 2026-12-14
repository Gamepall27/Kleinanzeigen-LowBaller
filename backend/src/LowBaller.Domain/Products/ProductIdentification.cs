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

    /// <summary>Not in the catalog: a search phrase was derived from the listing title (no AI involved).</summary>
    FreeText,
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

    /// <summary>Parts of a combination offer sold in addition to the main product. Empty for single products.</summary>
    public IReadOnlyList<BundleComponent> BundleComponents { get; init; } = [];

    /// <summary>Special edition of the main product, e.g. "Halo Edition".</summary>
    public string? Edition { get; init; }

    /// <summary>Configuration of a computer (CPU, GPU, RAM, storage, display). Null for other products.</summary>
    public DeviceSpecs? Specs { get; init; }

    /// <summary>Identification confidence between 0 and 1.</summary>
    public double Confidence { get; init; }

    public IdentificationMethod Method { get; init; }

    /// <summary>
    /// Search phrase for market data providers that search by text (e.g. "Apple iPhone 15 Pro").
    /// Also set for unidentified listings when a plausible phrase could be derived from the title.
    /// </summary>
    public string? SearchQuery { get; init; }

    /// <summary>True for products outside the reference catalog (identified by AI or from the title).</summary>
    public bool IsDynamicProduct => CatalogId?.StartsWith(DynamicIdPrefix, StringComparison.Ordinal) == true;

    /// <summary>Prefix of generated ids for products that are not in the reference catalog.</summary>
    public const string DynamicIdPrefix = "dyn:";
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// A stable key describing the product variant, independent of the individual listing.
    /// Market data is cached and fetched per key so that identical products are queried once.
    /// </summary>
    public string? VariantKey => CatalogId is null
        ? null
        : StorageGb is null ? CatalogId : $"{CatalogId}:{StorageGb}gb";
}
