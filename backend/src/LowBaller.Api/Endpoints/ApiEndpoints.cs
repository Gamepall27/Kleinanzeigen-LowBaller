using System.Reflection;
using LowBaller.Api.Contracts;
using LowBaller.Application.Abstractions;
using LowBaller.Application.Analysis;
using LowBaller.Application.Identification;
using LowBaller.Domain.Listings;
using LowBaller.Domain.Products;

namespace LowBaller.Api.Endpoints;

public static class ApiEndpoints
{
    /// <summary>Maximum number of comparables returned per analysis, to keep responses small.</summary>
    private const int MaxComparablesInResponse = 40;

    public static IEndpointRouteBuilder MapLowBallerApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireRateLimiting(RateLimitingSetup.PolicyName);

        api.MapPost("/listings/analyze", AnalyzeAsync)
            .WithName("AnalyzeListings")
            .WithSummary("Identify products and estimate market values for a batch of listings.")
            .Produces<AnalyzeListingsResponse>()
            .ProducesValidationProblem();

        api.MapPost("/products/identify", IdentifyAsync)
            .WithName("IdentifyProduct")
            .WithSummary("Structured product identification for a single listing text.")
            .Produces<ProductIdentification>()
            .ProducesValidationProblem();

        api.MapGet("/meta", GetMeta)
            .WithName("GetMeta")
            .WithSummary("Version, enabled market data providers and catalog information.")
            .Produces<MetaResponse>();

        api.MapAiEndpoints();

        return app;
    }

    private static async Task<IResult> AnalyzeAsync(
        AnalyzeListingsRequest request,
        IListingAnalysisService analysisService,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var errors = ListingDtoMapper.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // Identical listings in one batch are analysed once.
        var snapshots = request.Listings!
            .Select(ListingDtoMapper.ToSnapshot)
            .DistinctBy(snapshot => snapshot.ListingId)
            .ToArray();

        var results = await analysisService.AnalyzeBatchAsync(snapshots, cancellationToken).ConfigureAwait(false);
        var trimmed = results.Select(TrimComparables).ToArray();
        return TypedResults.Ok(new AnalyzeListingsResponse(trimmed, timeProvider.GetUtcNow(), trimmed.Any(r => r.IsSimulated)));
    }

    private static async Task<IResult> IdentifyAsync(
        IdentifyProductRequest request,
        IProductIdentificationService identificationService,
        CancellationToken cancellationToken)
    {
        var dto = new ListingDto { ListingId = "identify", Title = request.Title, Description = request.Description, Attributes = request.Attributes };
        var errors = ListingDtoMapper.ValidateListing(dto).ToDictionary(e => e.Field, e => new[] { e.Message });
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        ListingSnapshot snapshot = ListingDtoMapper.ToSnapshot(dto);
        var identification = await identificationService.IdentifyAsync(snapshot, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(identification);
    }

    private static MetaResponse GetMeta(IEnumerable<IMarketDataProvider> providers, IProductCatalog catalog, IProductExtractionAiProvider aiProvider)
    {
        var version = typeof(ApiEndpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev";
        return new MetaResponse(
            version.Split('+')[0],
            providers.Select(p => new ProviderInfo(p.Name, p.IsEnabled, p.IsSimulated)).ToArray(),
            catalog.Products.Count,
            catalog.Products.Select(p => p.Category).Distinct().Order().ToArray(),
            aiProvider.IsEnabled ? aiProvider.Name : null);
    }

    private static ListingAnalysis TrimComparables(ListingAnalysis analysis)
    {
        if (analysis.Valuation is null)
        {
            return analysis;
        }

        var ordered = analysis.Valuation.ComparableListings
            .OrderBy(c => c.ExclusionReason is null ? 0 : 1)
            .ThenByDescending(c => c.Weight)
            .Take(MaxComparablesInResponse)
            .Select(c => c with { Weight = Math.Round(c.Weight, 4), Similarity = Math.Round(c.Similarity, 3) })
            .ToArray();
        return analysis with { Valuation = analysis.Valuation with { ComparableListings = ordered } };
    }
}
