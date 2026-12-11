using LowBaller.Application.Identification;
using LowBaller.Application.Valuation;
using LowBaller.Domain.Listings;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Infrastructure.Catalog;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Support;

public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

public static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    public static readonly JsonProductCatalog Catalog = new();

    public static ProductIdentificationService CreateIdentificationService() =>
        new(Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance);

    public static ListingSnapshot Listing(string title, string? description = null, decimal? price = null, Dictionary<string, string>? attributes = null) => new()
    {
        ListingId = "123",
        Title = title,
        Description = description,
        Price = price,
        PriceKind = ListingPriceKind.Negotiable,
        Attributes = attributes ?? new Dictionary<string, string>(),
    };

    public static ProductIdentification Target(
        string catalogId = "apple-iphone-15-pro",
        int? storage = 256,
        ItemCondition condition = ItemCondition.VeryGood,
        double confidence = 0.9) => new()
    {
        IsIdentified = true,
        CatalogId = catalogId,
        Category = ProductCategory.Smartphone,
        Manufacturer = "Apple",
        Model = "iPhone 15 Pro",
        StorageGb = storage,
        Condition = condition,
        Confidence = confidence,
        Method = IdentificationMethod.CatalogExact,
    };

    public static ComparableListing Comparable(
        decimal price,
        PricePointType type = PricePointType.Sold,
        int ageDays = 5,
        string? id = null,
        string catalogId = "apple-iphone-15-pro",
        int? storage = 256,
        ItemCondition condition = ItemCondition.VeryGood,
        bool accessory = false,
        bool defective = false,
        bool simulated = false) => new()
    {
        Source = "Test",
        ExternalId = id ?? Guid.NewGuid().ToString("N"),
        Title = $"iPhone 15 Pro {storage} GB {price}",
        Price = price,
        PriceType = type,
        ObservedAt = Now.AddDays(-ageDays),
        CatalogId = catalogId,
        StorageGb = storage,
        Condition = condition,
        IsAccessoryOnly = accessory,
        IsDefective = defective,
        IsSimulated = simulated,
    };

    public static MarketValuationService CreateValuationService(ValuationOptions? options = null)
    {
        var wrapped = Options.Create(options ?? new ValuationOptions());
        return new MarketValuationService(new ComparableListingService(wrapped), wrapped, new FixedTimeProvider(Now));
    }
}
