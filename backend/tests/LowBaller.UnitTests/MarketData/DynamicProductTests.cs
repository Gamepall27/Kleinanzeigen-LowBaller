using System.Text.Json;
using LowBaller.Application.Abstractions;
using LowBaller.Application.Analysis;
using LowBaller.Application.Identification;
using LowBaller.Application.MarketData;
using LowBaller.Application.Pricing;
using LowBaller.Application.Valuation;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Infrastructure.Ai;
using LowBaller.Infrastructure.Caching;
using LowBaller.Infrastructure.MarketData;
using LowBaller.Infrastructure.MarketData.Ebay;
using LowBaller.UnitTests.Support;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.MarketData;

public sealed class DynamicProductTests
{
    private static MarketDataQuery Query(string searchQuery, string manufacturer = "", int? storage = null, string catalogId = "dyn:test") => new()
    {
        CatalogId = catalogId,
        VariantKey = storage is null ? catalogId : $"{catalogId}:{storage}gb",
        Category = ProductCategory.Unknown,
        Manufacturer = manufacturer,
        Model = searchQuery,
        StorageGb = storage,
        SearchQuery = searchQuery,
        IsDynamicProduct = catalogId.StartsWith("dyn:", StringComparison.Ordinal),
    };

    [Theory]
    [InlineData("Verkaufe Dyson V11 Absolute top Zustand", "Dyson V11 Absolute")]
    [InlineData("Lenovo Legion 5 Gaming Laptop RTX 3060 16GB RAM inkl. OVP", "Lenovo Legion 5 Gaming Laptop RTX")]
    [InlineData("Neuwertiger Thermomix TM6 mit Rechnung", "Thermomix TM6")]
    public void Builds_search_query_from_title(string title, string expected)
    {
        Assert.Equal(expected, SearchQueryBuilder.FromTitle(title, null, 6));
    }

    [Theory]
    [InlineData("Sofa")]
    [InlineData("Verkaufe top Zustand")]
    public void Rejects_titles_without_product_information(string title)
    {
        Assert.Null(SearchQueryBuilder.FromTitle(title, null, 6));
    }

    [Fact]
    public void Adds_brand_from_attributes()
    {
        Assert.Equal("Bosch Akkuschrauber GSR 18V", SearchQueryBuilder.FromTitle("Akkuschrauber GSR 18V", "Bosch", 6));
    }

    [Fact]
    public void Classifier_accepts_same_product_and_rates_related_products_lower()
    {
        var query = Query("Apple iPhone 15 Pro", "Apple", 256, "apple-iphone-15-pro");

        var same = ComparableTitleClassifier.Classify(query, "iPhone 15 Pro 256GB Titan Schwarz");
        var bigger = ComparableTitleClassifier.Classify(query, "Apple iPhone 15 Pro Max 256GB");
        var older = ComparableTitleClassifier.Classify(query, "Apple iPhone 14 Pro 128GB");
        var accessory = ComparableTitleClassifier.Classify(query, "Hülle für iPhone 15 Pro");

        Assert.True(same.MatchesProduct);
        Assert.Equal(1.0, same.Similarity);
        Assert.Equal(256, same.StorageGb);
        Assert.False(bigger.MatchesProduct);
        Assert.InRange(bigger.Similarity, 0.3, 0.8);
        Assert.False(older.MatchesProduct);
        Assert.True(older.Similarity < bigger.Similarity);
        Assert.True(accessory.IsAccessoryOnly);
    }

    [Fact]
    public void Classifier_keeps_variant_words_that_are_filler_words_elsewhere()
    {
        var query = Query("Apple iPhone 14 Plus", "Apple", 128, "apple-iphone-14-plus");

        Assert.True(ComparableTitleClassifier.Classify(query, "iPhone 14 Plus 128GB Mitternacht").MatchesProduct);
        Assert.False(ComparableTitleClassifier.Classify(query, "iPhone 14 128GB Mitternacht").MatchesProduct);
        Assert.Equal("MSI RTX 4070 Super", SearchQueryBuilder.FromTitle("MSI RTX 4070 Super super Zustand", null, 6));
    }

    [Fact]
    public void Same_offer_from_two_sources_counts_once()
    {
        var service = new ComparableListingService(Options.Create(new ValuationOptions()));
        var direct = TestData.Comparable(800) with { Source = "eBay", Url = new Uri("https://www.ebay.de/itm/123456789012?hash=x") };
        var viaAi = TestData.Comparable(800) with { Source = "KI", Url = new Uri("https://www.ebay.de/itm/iphone-15-pro/123456789012"), IsAiCollected = true };

        var prepared = service.Prepare(TestData.Target(), [viaAi, direct], TestData.Now);

        Assert.Null(prepared.Single(c => c.Listing.Source == "eBay").ExclusionReason);
        Assert.Equal("Duplikat (gleiches Angebot aus anderer Quelle)", prepared.Single(c => c.Listing.Source == "KI").ExclusionReason);
    }

    [Fact]
    public async Task Unknown_product_gets_search_query_but_stays_unidentified_without_ai()
    {
        var result = await TestData.CreateIdentificationService().IdentifyAsync(TestData.Listing("Dyson V11 Absolute Akkusauger"), CancellationToken.None);

        Assert.False(result.IsIdentified);
        Assert.Equal("Dyson V11 Absolute Akkusauger", result.SearchQuery);
    }

    [Fact]
    public async Task Ai_can_identify_products_outside_the_catalog()
    {
        var ai = new FakeAi(new AiExtractionResult
        {
            Manufacturer = "Dyson",
            Model = "V11 Absolute",
            SearchQuery = "Dyson V11 Absolute",
            Category = ProductCategory.Unknown,
            Confidence = 0.95,
        });
        var service = new ProductIdentificationService(TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai);

        var result = await service.IdentifyAsync(TestData.Listing("Akkusauger wie neu", "Dyson V11, kaum benutzt, sehr guter Zustand"), CancellationToken.None);

        Assert.True(result.IsIdentified);
        Assert.True(result.IsDynamicProduct);
        Assert.Equal("dyn:dyson-v-11-absolute", result.CatalogId);
        Assert.Equal(IdentificationMethod.Llm, result.Method);
        Assert.Equal(0.75, result.Confidence);
        Assert.Equal(ItemCondition.LikeNew, result.Condition);
    }

    [Fact]
    public async Task An_uncertain_main_product_of_a_bundle_is_taken_from_a_more_certain_ai()
    {
        var ai = new FakeAi(new AiExtractionResult { CatalogId = "microsoft-xbox-series-x", Confidence = 0.9 });
        var service = new ProductIdentificationService(TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai);

        // Two devices in the main part: the title split cannot separate them.
        var result = await service.IdentifyAsync(TestData.Listing("Xbox Series X PS5 + 2 Controller"), CancellationToken.None);

        Assert.Equal(IdentificationMethod.Llm, result.Method);
        Assert.Equal("microsoft-xbox-series-x", result.CatalogId);
        Assert.Equal(0.75, result.Confidence);
        Assert.Single(result.BundleComponents);
    }

    [Fact]
    public async Task Ai_answers_without_product_are_ignored()
    {
        var ai = new FakeAi(new AiExtractionResult { IsProduct = false, Confidence = 0.9 });
        var service = new ProductIdentificationService(TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai);

        var result = await service.IdentifyAsync(TestData.Listing("Umzugshilfe gesucht"), CancellationToken.None);

        Assert.False(result.IsIdentified);
    }

    [Fact]
    public async Task Ai_timeout_falls_back_instead_of_failing_the_analysis()
    {
        var ai = new ThrowingAi(new OperationCanceledException("provider timeout"));
        var service = new ProductIdentificationService(TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai);

        var result = await service.IdentifyAsync(TestData.Listing("Akkusauger wie neu"), CancellationToken.None);

        Assert.NotEqual(IdentificationMethod.Llm, result.Method);
    }

    [Fact]
    public async Task Caller_cancellation_is_passed_on_during_ai_extraction()
    {
        using var cancellation = new CancellationTokenSource();
        var ai = new ThrowingAi(new OperationCanceledException(), cancellation);
        var service = new ProductIdentificationService(TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.IdentifyAsync(TestData.Listing("Akkusauger wie neu"), cancellation.Token));
    }

    [Fact]
    public async Task Ai_results_are_cached_per_listing_text()
    {
        var ai = new FakeAi(new AiExtractionResult { Manufacturer = "Dyson", Model = "V11", Confidence = 0.9 });
        var service = new ProductIdentificationService(
            TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai, CreateCache());

        await service.IdentifyAsync(TestData.Listing("Akkusauger"), CancellationToken.None);
        await service.IdentifyAsync(TestData.Listing("Akkusauger"), CancellationToken.None);

        Assert.Equal(1, ai.Calls);
    }

    [Fact]
    public async Task Unknown_products_are_analyzed_with_a_text_based_source()
    {
        var provider = new FakeTextProvider(Enumerable.Range(0, 8)
            .Select(i => Comparable($"Dyson V11 Absolute Akkusauger {i}", 300 + (i * 5)))
            .ToArray());

        var result = await CreateAnalysis(provider).AnalyzeAsync(TestData.Listing("Dyson V11 Absolute Akkusauger", price: 250), CancellationToken.None);

        Assert.Equal(AnalysisStatus.Analyzed, result.Status);
        Assert.Equal(IdentificationMethod.FreeText, result.Product.Method);
        Assert.False(result.IsSimulated);
        Assert.InRange(result.Valuation!.EstimatedMarketValue!.Value, 280m, 340m);
        Assert.Contains(result.Explanation, line => line.Contains("Suchbegriff", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Accessory_named_after_a_catalog_device_is_identified_as_its_own_product()
    {
        var result = await TestData.CreateIdentificationService().IdentifyAsync(TestData.Listing("PS5 Controller"), CancellationToken.None);

        Assert.True(result.IsAccessoryOnly);
        Assert.False(result.CatalogId?.StartsWith("sony-playstation", StringComparison.Ordinal) ?? false);
        Assert.Equal("Sony PS5 Controller", result.SearchQuery);
        Assert.Empty(result.Accessories);
    }

    [Fact]
    public async Task Ai_names_the_accessory_and_never_binds_it_to_the_device()
    {
        var ai = new FakeAi(new AiExtractionResult
        {
            CatalogId = "sony-playstation-5-disc",
            Manufacturer = "Sony",
            Model = "DualSense Wireless-Controller",
            SearchQuery = "Sony DualSense Controller",
            IsAccessoryOnly = true,
            Confidence = 0.9,
        });
        var service = new ProductIdentificationService(TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai);

        var result = await service.IdentifyAsync(TestData.Listing("PS5 Controller"), CancellationToken.None);

        Assert.True(result.IsDynamicProduct);
        Assert.True(result.IsAccessoryOnly);
        Assert.Equal("DualSense Wireless-Controller", result.Model);
        Assert.Equal("Sony DualSense Controller", result.SearchQuery);
    }

    [Fact]
    public async Task Standalone_accessory_is_valued_with_accessory_comparables()
    {
        var provider = new FakeTextProvider(
        [
            .. Enumerable.Range(0, 8).Select(i => Comparable($"Sony PS5 DualSense Controller Weiß {i}", 45 + i)),
            Comparable("Ladestation für PS5 Controller", 20),
            Comparable("Sony PlayStation 5 Disc Konsole", 420),
        ]);

        var result = await CreateAnalysis(provider).AnalyzeAsync(TestData.Listing("PS5 Controller", price: 40), CancellationToken.None);

        Assert.Equal(AnalysisStatus.Analyzed, result.Status);
        Assert.True(result.Product.IsAccessoryOnly);
        Assert.InRange(result.Valuation!.EstimatedMarketValue!.Value, 40m, 55m);
        Assert.Contains(result.Valuation.ComparableListings, c => c.Listing.Title.StartsWith("Ladestation", StringComparison.Ordinal) && c.ExclusionReason == "Nur Zubehör");
    }

    [Fact]
    public async Task Parts_beyond_the_valuation_limit_are_reported_as_not_valued()
    {
        string[] games = ["Halo Infinite", "Forza Horizon", "Elden Ring", "Dark Souls", "Gears Tactics", "Hades Rogue", "Doom Eternal", "Cuphead Deluxe", "Starfield Premium", "Diablo Four"];
        var provider = new FakeTextProvider(
        [
            .. Enumerable.Range(0, 8).Select(i => Comparable($"Microsoft Xbox Series X Konsole {i}", 350 + i)),
            .. games.SelectMany((game, g) => Enumerable.Range(0, 8).Select(i => Comparable($"{game} {i}", 1000 + (g * 20) + i))),
        ]);

        var result = await CreateAnalysis(provider).AnalyzeAsync(
            TestData.Listing("Xbox Series X + " + string.Join(" + ", games), price: 550), CancellationToken.None);

        Assert.Equal(AnalysisStatus.Analyzed, result.Status);
        Assert.Equal(1 + games.Length, result.Bundle.Count);
        Assert.All(result.Bundle.Take(9), item => Assert.NotNull(item.TotalValue));
        Assert.All(result.Bundle.Skip(9), item => Assert.Null(item.TotalValue));
        Assert.Contains(result.Valuation!.ValuationWarnings, warning => warning.Contains("Nicht bewertet: Starfield Premium, Diablo Four", StringComparison.Ordinal));
    }

    [Fact]
    public void Classifier_treats_accessory_words_of_an_accessory_search_as_the_product()
    {
        var query = Query("Sony PS5 Controller", "Sony") with { IsAccessory = true };

        Assert.False(ComparableTitleClassifier.Classify(query, "Sony DualSense PS5 Controller Weiß").IsAccessoryOnly);
        Assert.True(ComparableTitleClassifier.Classify(query, "Ladestation für PS5 Controller").IsAccessoryOnly);
        Assert.True(ComparableTitleClassifier.Classify(Query("Sony PS5", "Sony"), "Sony DualSense PS5 Controller Weiß").IsAccessoryOnly);
    }

    [Fact]
    public async Task Bundle_value_is_the_sum_of_its_valued_parts()
    {
        var provider = new FakeTextProvider(
        [
            .. Enumerable.Range(0, 8).Select(i => Comparable($"Microsoft Xbox Series X 1TB Konsole {i}", 300 + i)),
            .. Enumerable.Range(0, 8).Select(i => Comparable($"Thrustmaster TMX Lenkrad Force Feedback {i}", 120 + i)),
            .. Enumerable.Range(0, 8).Select(i => Comparable($"Xbox Series X Controller Wireless {i}", 40 + i)),
        ]);

        var result = await CreateAnalysis(provider).AnalyzeAsync(
            TestData.Listing("Xbox Series X Halo Edition + TMX Lenkrad + 2 Controller + Spiele", price: 550), CancellationToken.None);

        Assert.Equal(AnalysisStatus.Analyzed, result.Status);
        Assert.Equal(4, result.Bundle.Count);
        Assert.Equal("Main", result.Bundle[0].Kind);
        Assert.Contains("Halo Edition", result.Bundle[0].Name, StringComparison.Ordinal);
        Assert.InRange(result.Bundle[1].TotalValue!.Value, 110m, 135m);
        Assert.Equal(2, result.Bundle[2].Quantity);
        Assert.InRange(result.Bundle[2].TotalValue!.Value, 75m, 100m);
        Assert.Null(result.Bundle[3].TotalValue);

        var sum = result.Bundle.Sum(item => item.TotalValue ?? 0);
        Assert.Equal(Math.Round(sum, 0), result.Valuation!.EstimatedMarketValue);
        Assert.True(result.Valuation.ConfidenceScore < result.Bundle[0].ConfidenceScore);
        Assert.Contains(result.Valuation.ValuationWarnings, w => w.StartsWith("Nicht bewertet: Spiele", StringComparison.Ordinal));
        Assert.Contains(result.Explanation, line => line.StartsWith("Kombi-Angebot:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ai_bundle_items_replace_the_title_split()
    {
        var ai = new FakeAi(new AiExtractionResult
        {
            Manufacturer = "Microsoft",
            Model = "Xbox Series X",
            Confidence = 0.9,
            Edition = "Halo Infinite Limited Edition",
            BundleItems =
            [
                new BundleComponent { Name = "Thrustmaster TMX", SearchQuery = "Thrustmaster TMX Force Feedback", Kind = BundleComponentKind.Product },
                new BundleComponent { Name = "Xbox Wireless Controller", SearchQuery = "Xbox Series Controller", Quantity = 2, Kind = BundleComponentKind.Accessory },
            ],
        });
        var service = new ProductIdentificationService(TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance, ai);

        var result = await service.IdentifyAsync(TestData.Listing("Xbox Series X Halo Edition + TMX Lenkrad + 2 Controller + Spiele"), CancellationToken.None);

        Assert.Equal("microsoft-xbox-series-x", result.CatalogId);
        Assert.Equal("Halo Infinite Limited Edition", result.Edition);
        Assert.Equal(["Thrustmaster TMX", "Xbox Wireless Controller"], result.BundleComponents.Select(c => c.Name));
    }

    [Fact]
    public async Task Single_products_have_no_bundle()
    {
        var result = await TestData.CreateIdentificationService().IdentifyAsync(TestData.Listing("Xbox Series X 1TB mit OVP"), CancellationToken.None);

        Assert.Empty(result.BundleComponents);
    }

    [Fact]
    public void Parses_bundle_items_from_ai_answer()
    {
        var result = ProductExtractionPrompt.Parse("""
            { "is_product": true, "catalog_id": "microsoft-xbox-series-x", "category": "GameConsole", "manufacturer": "Microsoft",
              "model": "Xbox Series X", "search_query": "Xbox Series X", "storage_gb": 1024, "condition": "LikeNew",
              "is_accessory_only": false, "confidence": 0.9, "edition": "Halo Edition",
              "bundle_items": [
                { "name": "Thrustmaster TMX", "search_query": "Thrustmaster TMX", "quantity": 1, "kind": "product" },
                { "name": "Controller", "search_query": "Xbox Controller", "quantity": 2, "kind": "accessory" },
                { "name": "Spiele", "search_query": "Spiele", "quantity": 1, "kind": "unspecified" } ] }
            """);

        Assert.NotNull(result);
        Assert.Equal("Halo Edition", result.Edition);
        Assert.Equal(3, result.BundleItems.Count);
        Assert.Equal(2, result.BundleItems[1].Quantity);
        Assert.Equal(BundleComponentKind.Accessory, result.BundleItems[1].Kind);
        Assert.Null(result.BundleItems[2].SearchQuery);
        Assert.False(result.BundleItems[2].CanBeValued);
    }

    [Fact]
    public async Task Unknown_products_are_not_identified_without_a_text_based_source()
    {
        var time = new FixedTimeProvider(TestData.Now);
        var mock = new MockMarketDataProvider(TestData.Catalog, Options.Create(new MockMarketDataOptions { Enabled = true }), time);

        var result = await CreateAnalysis(mock).AnalyzeAsync(TestData.Listing("Dyson V11 Absolute Akkusauger", price: 250), CancellationToken.None);

        Assert.Equal(AnalysisStatus.NotIdentified, result.Status);
    }

    [Fact]
    public void Similar_products_get_lower_weight_and_unrelated_ones_are_excluded()
    {
        var service = new ComparableListingService(Options.Create(new ValuationOptions()));
        var target = TestData.Target(catalogId: "dyn:lenovo-legion-5", storage: 512);

        var prepared = service.Prepare(target, [
            TestData.Comparable(800, catalogId: "dyn:lenovo-legion-5", storage: 512) with { Similarity = 1 },
            TestData.Comparable(850, catalogId: null!, storage: 512) with { Similarity = 0.6 },
            TestData.Comparable(900, catalogId: "dyn:lenovo-legion-5", storage: 1024) with { Similarity = 1 },
            TestData.Comparable(200, catalogId: null!, storage: 512) with { Similarity = 0.2 },
        ], TestData.Now);

        Assert.True(prepared[0].Similarity > prepared[1].Similarity);
        Assert.Null(prepared[2].ExclusionReason);
        Assert.Equal(0.5, prepared[2].Similarity, 3);
        Assert.Equal("Zu unähnliches Produkt", prepared[3].ExclusionReason);
    }

    [Fact]
    public void Web_research_keeps_only_prices_with_verified_source_links()
    {
        using var report = JsonDocument.Parse("""
            [
              { "url": "https://www.ebay.de/itm/111", "title": "Dyson V11 Absolute", "price_eur": 299.0, "price_type": "sold", "condition": "Good", "observed_date": "2026-12-01", "similarity": 1.0 },
              { "url": "https://example.com/made-up", "title": "Dyson V11 Absolute", "price_eur": 150.0, "price_type": "sold", "condition": "Good", "observed_date": null, "similarity": 1.0 },
              { "url": "https://www.rebuy.de/i,123", "title": "Dyson V10 Absolute", "price_eur": 249.0, "price_type": "dealer", "condition": "VeryGood", "observed_date": null, "similarity": 0.7 }
            ]
            """);
        var sources = new HashSet<string>
        {
            AnthropicWebResearchMarketDataProvider.NormalizeUrl(new Uri("https://www.ebay.de/itm/111/")),
            AnthropicWebResearchMarketDataProvider.NormalizeUrl(new Uri("https://www.rebuy.de/i,123")),
        };

        var listings = AnthropicWebResearchMarketDataProvider.ToComparables(
            Query("Dyson V11 Absolute", "Dyson"), report.RootElement, sources, TestData.Now, out var rejected);

        Assert.Equal(1, rejected);
        Assert.Equal(2, listings.Count);
        Assert.All(listings, listing => Assert.True(listing.IsAiCollected));
        Assert.Equal(PricePointType.Sold, listings[0].PriceType);
        Assert.Equal("dyn:test", listings[0].CatalogId);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), listings[0].ObservedAt);
        Assert.Null(listings[1].CatalogId);
        Assert.Equal(0.7, listings[1].Similarity);
    }

    [Fact]
    public void Ebay_results_are_mapped_with_links_and_relevance()
    {
        using var json = JsonDocument.Parse("""
            {
              "itemSummaries": [
                { "itemId": "v1|1|0", "title": "Dyson V11 Absolute Akkusauger", "price": { "value": "289.00", "currency": "EUR" },
                  "conditionId": "3000", "itemWebUrl": "https://www.ebay.de/itm/1",
                  "shippingOptions": [ { "shippingCost": { "value": "4.99", "currency": "EUR" } } ] },
                { "itemId": "v1|2|0", "title": "Akku für Dyson V11", "price": { "value": "39.00", "currency": "EUR" },
                  "conditionId": "1500", "itemWebUrl": "https://www.ebay.de/itm/2" },
                { "itemId": "v1|3|0", "title": "Dyson V11 Absolute generalüberholt", "price": { "value": "319.00", "currency": "EUR" },
                  "conditionId": "2500", "itemWebUrl": "https://www.ebay.de/itm/3" }
              ]
            }
            """);

        var listings = EbayBrowseMarketDataProvider.Parse(Query("Dyson V11 Absolute", "Dyson"), json.RootElement, TestData.Now);

        Assert.Equal(3, listings.Count);
        Assert.Equal(289m, listings[0].Price);
        Assert.Equal(4.99m, listings[0].ShippingCost);
        Assert.Equal(PricePointType.ActiveListing, listings[0].PriceType);
        Assert.Equal(new Uri("https://www.ebay.de/itm/1"), listings[0].Url);
        Assert.Equal("dyn:test", listings[0].CatalogId);
        Assert.True(listings[1].IsAccessoryOnly);
        Assert.Equal(PricePointType.Refurbished, listings[2].PriceType);
    }

    [Fact]
    public void Parses_ai_extraction_answer()
    {
        var result = ProductExtractionPrompt.Parse("""
            { "is_product": true, "catalog_id": null, "category": "Laptop", "manufacturer": "Lenovo", "model": "Legion 5 15ACH6H",
              "search_query": "Lenovo Legion 5 RTX 3060", "storage_gb": 512, "condition": "VeryGood", "is_accessory_only": false, "confidence": 0.8 }
            """);

        Assert.NotNull(result);
        Assert.Equal(ProductCategory.Laptop, result.Category);
        Assert.Equal("Legion 5 15ACH6H", result.Model);
        Assert.Equal(512, result.StorageGb);
        Assert.Equal(ItemCondition.VeryGood, result.Condition);
        Assert.Equal(0.8, result.Confidence);
    }

    private static ComparableListing Comparable(string title, decimal price) => new()
    {
        Source = "Fake",
        ExternalId = title,
        Title = title,
        Price = price,
        PriceType = PricePointType.ActiveListing,
        ObservedAt = TestData.Now.AddDays(-2),
        Url = new Uri("https://www.ebay.de/itm/" + price),
    };

    private static DistributedCacheService CreateCache() =>
        new(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), NullLogger<DistributedCacheService>.Instance);

    private static ListingAnalysisService CreateAnalysis(IMarketDataProvider provider)
    {
        var time = new FixedTimeProvider(TestData.Now);
        var aggregation = new MarketDataAggregationService([provider], CreateCache(), Options.Create(new MarketDataOptions()), time, NullLogger<MarketDataAggregationService>.Instance);
        return new ListingAnalysisService(
            TestData.CreateIdentificationService(),
            aggregation,
            TestData.CreateValuationService(),
            new PriceRatingClassifier(Options.Create(new PriceRatingOptions())),
            new NegotiationService(),
            time);
    }

    private sealed class ThrowingAi(Exception exception, CancellationTokenSource? cancelBeforeThrow = null) : IProductExtractionAiProvider
    {
        public string Name => "Throwing";

        public bool IsEnabled => true;

        public async Task<AiExtractionResult?> ExtractAsync(UntrustedListingText listing, IReadOnlyList<CatalogProduct> candidates, CancellationToken cancellationToken)
        {
            if (cancelBeforeThrow is not null)
            {
                await cancelBeforeThrow.CancelAsync();
            }

            throw exception;
        }
    }

    private sealed class FakeAi(AiExtractionResult result) : IProductExtractionAiProvider
    {
        public int Calls { get; private set; }

        public string Name => "Fake";

        public bool IsEnabled => true;

        public Task<AiExtractionResult?> ExtractAsync(UntrustedListingText listing, IReadOnlyList<CatalogProduct> candidates, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<AiExtractionResult?>(result);
        }
    }

    /// <summary>A text-searching provider that classifies titles like the real ones do.</summary>
    private sealed class FakeTextProvider(ComparableListing[] listings) : IMarketDataProvider
    {
        public string Name => "FakeText";

        public bool IsSimulated => false;

        public bool IsEnabled => true;

        public bool SupportsDynamicProducts => true;

        public Task<MarketDataResult> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new MarketDataResult
            {
                ProviderName = Name,
                Listings = listings.Select(listing =>
                {
                    var classification = ComparableTitleClassifier.Classify(query, listing.Title);
                    return listing with
                    {
                        CatalogId = classification.MatchesProduct ? query.CatalogId : null,
                        Similarity = classification.Similarity,
                        IsAccessoryOnly = classification.IsAccessoryOnly,
                    };
                }).ToArray(),
            });
    }
}
