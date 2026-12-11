using LowBaller.Application.Analysis;
using LowBaller.Domain.Products;

namespace LowBaller.Api.Contracts;

public sealed record AnalyzeListingsResponse(IReadOnlyList<ListingAnalysis> Results, DateTimeOffset GeneratedAt, bool ContainsSimulatedData);

public sealed record ProviderInfo(string Name, bool Enabled, bool Simulated);

/// <summary>Version, market data providers, catalog size and the active AI product recognition (e.g. "Ollama qwen3.5:4b", null when off).</summary>
public sealed record MetaResponse(
    string Version,
    IReadOnlyList<ProviderInfo> Providers,
    int CatalogProductCount,
    IReadOnlyList<ProductCategory> SupportedCategories,
    string? ProductRecognition);

public sealed record IdentifyProductRequest(string? Title, string? Description, IReadOnlyDictionary<string, string>? Attributes);
