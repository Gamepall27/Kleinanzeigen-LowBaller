using LowBaller.Application.Abstractions;
using LowBaller.Application.Caching;
using LowBaller.Infrastructure.Caching;
using LowBaller.Infrastructure.Catalog;
using LowBaller.Infrastructure.MarketData;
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

        services.Configure<MockMarketDataOptions>(configuration.GetSection(MockMarketDataOptions.SectionName));
        services.AddSingleton<IMarketDataProvider, MockMarketDataProvider>();

        return services;
    }
}
