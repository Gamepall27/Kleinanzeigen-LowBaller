using LowBaller.Application.Abstractions;
using LowBaller.Application.Caching;
using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Caching;
using LowBaller.Infrastructure.Catalog;
using LowBaller.Infrastructure.MarketData;
using LowBaller.Infrastructure.MarketData.Ebay;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LowBaller.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddLowBallerInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IProductCatalog, JsonProductCatalog>();

        var redisConnection = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redisConnection))
        {
            services.AddDistributedMemoryCache();
        }
        else
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnection;
                options.InstanceName = "lowballer:";
            });
        }

        services.AddSingleton<ICacheService, DistributedCacheService>();

        // Claude (product recognition + web research). Key from config or ANTHROPIC_API_KEY, server side only.
        services.Configure<AnthropicOptions>(configuration.GetSection(AnthropicOptions.SectionName));
        services.PostConfigure<AnthropicOptions>(options =>
        {
            if (string.IsNullOrWhiteSpace(options.ApiKey))
            {
                options.ApiKey = configuration["ANTHROPIC_API_KEY"];
            }
        });
        services.AddSingleton<AnthropicGateway>();
        services.AddSingleton<IProductExtractionAiProvider, AnthropicProductExtractionProvider>();
        services.AddSingleton<IMarketDataProvider, AnthropicWebResearchMarketDataProvider>();

        // eBay Browse API. Credentials from config or EBAY_CLIENT_ID / EBAY_CLIENT_SECRET.
        services.Configure<EbayOptions>(configuration.GetSection(EbayOptions.SectionName));
        services.PostConfigure<EbayOptions>(options =>
        {
            if (string.IsNullOrWhiteSpace(options.ClientId))
            {
                options.ClientId = configuration["EBAY_CLIENT_ID"];
            }

            if (string.IsNullOrWhiteSpace(options.ClientSecret))
            {
                options.ClientSecret = configuration["EBAY_CLIENT_SECRET"];
            }
        });
        services.AddHttpClient(EbayBrowseMarketDataProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<IMarketDataProvider, EbayBrowseMarketDataProvider>();

        // Simulated data is never mixed with real data: once a real source is configured, the simulator is off.
        services.Configure<MockMarketDataOptions>(configuration.GetSection(MockMarketDataOptions.SectionName));
        services.PostConfigure<MockMarketDataOptions>(options =>
        {
            var hasRealSource = !string.IsNullOrWhiteSpace(configuration["EBAY_CLIENT_ID"] ?? configuration["MarketData:Ebay:ClientId"])
                || !string.IsNullOrWhiteSpace(configuration["ANTHROPIC_API_KEY"] ?? configuration["Ai:Anthropic:ApiKey"]);
            if (hasRealSource)
            {
                options.Enabled = false;
            }
        });
        services.AddSingleton<IMarketDataProvider, MockMarketDataProvider>();

        return services;
    }
}
