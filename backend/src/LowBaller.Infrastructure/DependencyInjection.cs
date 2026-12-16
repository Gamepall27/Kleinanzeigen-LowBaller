using LowBaller.Application.Abstractions;
using LowBaller.Application.Valuation;
using LowBaller.Application.Caching;
using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Ai.Runtime;
using LowBaller.Infrastructure.Caching;
using LowBaller.Infrastructure.Catalog;
using LowBaller.Infrastructure.MarketData;
using LowBaller.Infrastructure.MarketData.Ebay;
using LowBaller.Infrastructure.Updates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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

        // AI mode (auto / local / anthropic). Can be switched while the server runs via the user settings file.
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);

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
        services.AddSingleton<AnthropicProductExtractionProvider>();
        services.AddHttpClient(AnthropicConnectionCheck.HttpClientName);
        services.AddSingleton<AnthropicConnectionCheck>();

        // Local model via Ollama (e.g. Qwen), only for product recognition. URL and model from config or
        // OLLAMA_URL / OLLAMA_MODEL. The URL can point to another machine, e.g. over Tailscale.
        services.Configure<OllamaOptions>(configuration.GetSection(OllamaOptions.SectionName));
        services.PostConfigure<OllamaOptions>(options =>
        {
            if (options.BaseUrl is null && Uri.TryCreate(configuration["OLLAMA_URL"], UriKind.Absolute, out var url))
            {
                options.BaseUrl = url;
            }

            if (configuration["OLLAMA_MODEL"] is { Length: > 0 } model)
            {
                options.Model = model;
            }

            // Without an address: Ollama's default address on this machine. It counts as set up when LowBaller may start
            // Ollama itself (Windows setup); otherwise only mode Local uses it, which can be switched on at runtime.
            if (options.BaseUrl is null)
            {
                options.BaseUrl = OllamaOptions.DefaultBaseUrl;
                options.UsesImplicitBaseUrl = !options.CanStartProcess;
            }

            // new Uri(base, "api/chat") drops the last path segment unless the base ends with a slash.
            if (options.BaseUrl is { } baseUrl && !baseUrl.AbsolutePath.EndsWith('/'))
            {
                options.BaseUrl = new Uri(baseUrl.AbsoluteUri + "/");
            }
        });
        services.AddHttpClient(OllamaProductExtractionProvider.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<OllamaRequestGate>();
        services.AddSingleton<IOllamaProcessLauncher, OllamaProcessLauncher>();
        services.AddSingleton<OllamaRuntime>();
        services.AddSingleton<AiStatusService>();
        services.AddSingleton(provider => new OllamaProductExtractionProvider(
            provider.GetRequiredService<IHttpClientFactory>(),
            provider.GetRequiredService<IOptions<OllamaOptions>>(),
            provider.GetRequiredService<OllamaRequestGate>(),
            provider.GetRequiredService<ILogger<OllamaProductExtractionProvider>>(),
            provider.GetRequiredService<OllamaRuntime>()));
        services.AddSingleton<IComponentScoreEstimator, OllamaComponentScoreEstimator>();
        services.AddSingleton(ComponentPerformanceIndex.Shared);
        services.Configure<BlenderOpenDataOptions>(configuration.GetSection(BlenderOpenDataOptions.SectionName));
        services.AddHttpClient(BlenderOpenDataRefreshService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60));
        services.AddHostedService<BlenderOpenDataRefreshService>();

        // Automatic updates from the GitHub releases; only active in the Windows service (see UpdateEnvironment).
        services.Configure<UpdateOptions>(configuration.GetSection(UpdateOptions.SectionName));
        services.TryAddSingleton(new UpdateEnvironment(CanInstall: false, CurrentVersion: "0.0.0"));
        services.TryAddSingleton<ISetupLauncher, ProcessSetupLauncher>();
        services.AddHttpClient(GitHubReleaseClient.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(30));
        services.AddSingleton<GitHubReleaseClient>();
        services.AddSingleton<UpdateService>();
        services.AddHostedService(provider => provider.GetRequiredService<UpdateService>());

        // One recognition provider, chosen per request by the AI mode (auto: local model if set up, otherwise Claude).
        services.AddSingleton<IProductExtractionAiProvider, SelectingProductExtractionProvider>();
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

            if (bool.TryParse(configuration["EBAY_FAKE_API"], out var fake) && fake)
            {
                options.UseFakeApi = true;
            }

            if (options.UseFakeApi)
            {
                options.ClientId = "simulation";
                options.ClientSecret = "simulation";
            }
        });
        var useFakeEbay = configuration.GetValue<bool>("MarketData:Ebay:UseFakeApi") || configuration.GetValue<bool>("EBAY_FAKE_API");
        var ebayClient = services.AddHttpClient(EbayBrowseMarketDataProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        if (useFakeEbay)
        {
            // Test mode: answers come from the in-process eBay stand-in, nothing is sent to eBay.
            ebayClient.ConfigurePrimaryHttpMessageHandler(provider =>
                new FakeEbayApiHandler(provider.GetRequiredService<IProductCatalog>(), provider.GetService<TimeProvider>() ?? TimeProvider.System));
        }

        services.AddSingleton<IMarketDataProvider, EbayBrowseMarketDataProvider>();

        // Simulated data is never mixed with real data: once a real source is configured, the simulator is off.
        services.Configure<MockMarketDataOptions>(configuration.GetSection(MockMarketDataOptions.SectionName));
        services.PostConfigure<MockMarketDataOptions>(options =>
        {
            var hasRealSource = !string.IsNullOrWhiteSpace(configuration["EBAY_CLIENT_ID"] ?? configuration["MarketData:Ebay:ClientId"])
                || !string.IsNullOrWhiteSpace(configuration["ANTHROPIC_API_KEY"] ?? configuration["Ai:Anthropic:ApiKey"]);
            // The eBay stand-in replaces the catalog simulator, so simulated prices are not counted twice.
            if (hasRealSource || useFakeEbay)
            {
                options.Enabled = false;
            }
        });
        services.AddSingleton<IMarketDataProvider, MockMarketDataProvider>();

        return services;
    }
}
