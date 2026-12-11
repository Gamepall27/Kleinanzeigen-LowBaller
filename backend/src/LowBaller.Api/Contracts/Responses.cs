using LowBaller.Application.Analysis;
using LowBaller.Domain.Products;

namespace LowBaller.Api.Contracts;

public sealed record AnalyzeListingsResponse(IReadOnlyList<ListingAnalysis> Results, DateTimeOffset GeneratedAt, bool ContainsSimulatedData);

public sealed record ProviderInfo(string Name, bool Enabled, bool Simulated);

public sealed record MetaResponse(string Version, IReadOnlyList<ProviderInfo> Providers, int CatalogProductCount, IReadOnlyList<ProductCategory> SupportedCategories);

public sealed record IdentifyProductRequest(string? Title, string? Description, IReadOnlyDictionary<string, string>? Attributes);
