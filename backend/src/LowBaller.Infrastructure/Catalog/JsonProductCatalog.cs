using System.Text.Json;
using System.Text.Json.Serialization;
using LowBaller.Application.Abstractions;

namespace LowBaller.Infrastructure.Catalog;

/// <summary>
/// Product catalog loaded from the embedded <c>product-catalog.json</c>.
/// New products and categories are added there without code changes.
/// </summary>
public sealed class JsonProductCatalog : IProductCatalog
{
    private const string ResourceName = "LowBaller.Infrastructure.Catalog.product-catalog.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, CatalogProduct> _byId;

    public JsonProductCatalog()
        : this(LoadEmbedded())
    {
    }

    public JsonProductCatalog(IReadOnlyList<CatalogProduct> products)
    {
        ArgumentNullException.ThrowIfNull(products);
        Products = products;
        _byId = products.ToDictionary(product => product.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<CatalogProduct> Products { get; }

    public CatalogProduct? FindById(string id) => _byId.GetValueOrDefault(id);

    public static IReadOnlyList<CatalogProduct> Parse(Stream json)
    {
        var document = JsonSerializer.Deserialize<CatalogDocument>(json, SerializerOptions)
            ?? throw new InvalidOperationException("Product catalog is empty.");
        return document.Products;
    }

    private static IReadOnlyList<CatalogProduct> LoadEmbedded()
    {
        using var stream = typeof(JsonProductCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} not found.");
        return Parse(stream);
    }

    private sealed record CatalogDocument(IReadOnlyList<CatalogProduct> Products);
}
