using System.Net;
using LowBaller.Application.Abstractions;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Infrastructure;
using LowBaller.Infrastructure.MarketData;
using LowBaller.Infrastructure.MarketData.Ebay;
using LowBaller.UnitTests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.MarketData;

public sealed class FakeEbayApiTests
{
    private static MarketDataQuery Query(string searchQuery) => new()
    {
        CatalogId = "dyn:test",
        VariantKey = "dyn:test",
        Category = ProductCategory.Unknown,
        Manufacturer = "Dyson",
        Model = searchQuery,
        SearchQuery = searchQuery,
        IsDynamicProduct = true,
    };

    [Fact]
    public async Task Real_ebay_provider_works_end_to_end_against_the_stand_in()
    {
        using var services = BuildServices(new() { ["EBAY_FAKE_API"] = "true" });
        var providers = services.GetServices<IMarketDataProvider>().ToArray();
        var ebay = Assert.Single(providers, p => p is EbayBrowseMarketDataProvider);

        Assert.True(ebay.IsEnabled);
        Assert.True(ebay.IsSimulated);
        Assert.Equal("eBay-Simulation", ebay.Name);
        Assert.False(Assert.Single(providers, p => p is MockMarketDataProvider).IsEnabled);

        var result = await ebay.GetComparablesAsync(Query("Dyson V11 Absolute"), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.True(result.IsSimulated);
        Assert.True(result.Listings.Count >= 14);
        Assert.All(result.Listings, l => Assert.True(l.IsSimulated));
        Assert.All(result.Listings, l => Assert.Equal("eBay-Simulation", l.Source));
        Assert.Contains(result.Listings, l => l.IsAccessoryOnly);
        Assert.Contains(result.Listings, l => l.IsDefective);
        Assert.Contains(result.Listings, l => l.PriceType == PricePointType.Refurbished || l.PriceType == PricePointType.ActiveListing);
        Assert.All(result.Listings, l => Assert.Null(l.Url));
    }

    [Fact]
    public async Task Stand_in_is_deterministic_per_search_text()
    {
        using var services = BuildServices(new() { ["EBAY_FAKE_API"] = "true" });
        var ebay = services.GetServices<IMarketDataProvider>().OfType<EbayBrowseMarketDataProvider>().Single();

        var first = await ebay.GetComparablesAsync(Query("Thermomix TM6"), CancellationToken.None);
        var second = await ebay.GetComparablesAsync(Query("Thermomix TM6"), CancellationToken.None);

        Assert.Equal(first.Listings.Select(l => l.Price), second.Listings.Select(l => l.Price));
    }

    [Fact]
    public async Task Stand_in_prices_accessories_like_accessories()
    {
        using var services = BuildServices(new() { ["EBAY_FAKE_API"] = "true" });
        var ebay = services.GetServices<IMarketDataProvider>().OfType<EbayBrowseMarketDataProvider>().Single();

        var result = await ebay.GetComparablesAsync(Query("Sony DualSense Controller PS5") with { IsAccessory = true }, CancellationToken.None);

        var products = result.Listings.Where(l => !l.IsAccessoryOnly && !l.IsDefective).Select(l => l.Price).ToArray();
        Assert.NotEmpty(products);
        Assert.All(products, price => Assert.InRange(price, 10m, 200m));
    }

    [Fact]
    public async Task Stand_in_rejects_search_without_token_like_ebay()
    {
        using var handler = new FakeEbayApiHandler(TestData.Catalog, new FixedTimeProvider(TestData.Now));
        using var client = new HttpClient(handler);

        var response = await client.GetAsync(new Uri("https://fake-ebay.invalid/buy/browse/v1/item_summary/search?q=Dyson"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Without_flag_the_real_ebay_api_is_used()
    {
        using var services = BuildServices(new() { ["EBAY_CLIENT_ID"] = "id", ["EBAY_CLIENT_SECRET"] = "secret" });
        var ebay = services.GetServices<IMarketDataProvider>().OfType<EbayBrowseMarketDataProvider>().Single();
        var options = services.GetRequiredService<IOptions<EbayOptions>>().Value;

        Assert.False(ebay.IsSimulated);
        Assert.Equal("eBay", ebay.Name);
        Assert.Equal("https://api.ebay.com", options.ApiBaseUrl);
    }

    private static ServiceProvider BuildServices(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(TestData.Now));
        services.AddLowBallerInfrastructure(configuration);
        return services.BuildServiceProvider();
    }
}
