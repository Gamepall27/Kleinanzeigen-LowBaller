using LowBaller.Application.Analysis;
using LowBaller.Application.Identification;
using LowBaller.Application.MarketData;
using LowBaller.Application.Pricing;
using LowBaller.Application.Valuation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LowBaller.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddLowBallerApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IdentificationOptions>(configuration.GetSection(IdentificationOptions.SectionName));
        services.Configure<ValuationOptions>(configuration.GetSection(ValuationOptions.SectionName));
        services.Configure<MarketDataOptions>(configuration.GetSection(MarketDataOptions.SectionName));
        services.Configure<PriceRatingOptions>(configuration.GetSection(PriceRatingOptions.SectionName));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IProductIdentificationService, ProductIdentificationService>();
        services.AddSingleton<IComparableListingService, ComparableListingService>();
        services.AddSingleton<IMarketValuationService, MarketValuationService>();
        services.AddSingleton<IPriceRatingClassifier, PriceRatingClassifier>();
        services.AddSingleton<INegotiationService, NegotiationService>();
        services.AddSingleton<IMarketDataAggregationService, MarketDataAggregationService>();
        services.AddSingleton<IListingAnalysisService, ListingAnalysisService>();
        return services;
    }
}
