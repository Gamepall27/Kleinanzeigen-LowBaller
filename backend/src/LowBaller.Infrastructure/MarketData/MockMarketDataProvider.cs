using System.Globalization;
using System.Text;
using LowBaller.Application.Abstractions;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.MarketData;

public sealed class MockMarketDataOptions
{
    public const string SectionName = "MarketData:Mock";

    /// <summary>
    /// Enable the simulation provider. Off by default: only for development and tests. It is switched off
    /// automatically as soon as a real source (eBay or Anthropic key) is configured.
    /// </summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// Generates reproducible, clearly labelled SIMULATED comparables for development and tests.
/// The same product variant on the same day always yields the same data. The data deliberately contains
/// outliers, accessories, a defective device, a duplicate, other storage variants and a new-price reference,
/// so the cleaning logic of the valuation engine is exercised end to end.
/// It never claims to be real market data: every listing is flagged <see cref="ComparableListing.IsSimulated"/>
/// and has no source URL.
/// </summary>
public sealed class MockMarketDataProvider(
    IProductCatalog catalog,
    IOptions<MockMarketDataOptions> options,
    TimeProvider timeProvider) : IMarketDataProvider
{
    public const string ProviderName = "Simulation";

    private static readonly (ItemCondition Condition, double Probability, double Factor)[] Conditions =
    [
        (ItemCondition.LikeNew, 0.15, 1.04),
        (ItemCondition.VeryGood, 0.35, 1.0),
        (ItemCondition.Good, 0.35, 0.93),
        (ItemCondition.Acceptable, 0.15, 0.82),
    ];

    public string Name => ProviderName;

    public bool IsSimulated => true;

    public bool IsEnabled => options.Value.Enabled;

    public Task<MarketDataResult> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var product = catalog.FindById(query.CatalogId);
        if (product is null || product.SimulationAnchorPriceEur <= 0)
        {
            return Task.FromResult(new MarketDataResult { ProviderName = Name, Listings = [], IsSimulated = true });
        }

        return Task.FromResult(new MarketDataResult
        {
            ProviderName = Name,
            Listings = Generate(product, query),
            IsSimulated = true,
        });
    }

    private List<ComparableListing> Generate(CatalogProduct product, MarketDataQuery query)
    {
        var today = new DateTimeOffset(timeProvider.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero);
        var random = new Random(StableSeed(query.VariantKey));
        var storage = query.StorageGb ?? product.BaseStorageGb;
        var basePrice = (double)product.SimulationAnchorPriceEur * StorageFactor(product, storage);
        var title = storage is null ? product.Model : $"{product.Model} {storage} GB";
        var listings = new List<ComparableListing>();
        var count = 16 + random.Next(0, 7);

        for (var i = 0; i < count; i++)
        {
            var typeRoll = random.NextDouble();
            var (type, typeFactor, seller) = typeRoll switch
            {
                < 0.40 => (PricePointType.Sold, 1.0, SellerType.Private),
                < 0.85 => (PricePointType.ActiveListing, 1.08, SellerType.Private),
                < 0.95 => (PricePointType.Dealer, 1.17, SellerType.Commercial),
                _ => (PricePointType.Refurbished, 1.17, SellerType.Commercial),
            };

            var (condition, conditionFactor) = PickCondition(random);
            var noise = Math.Exp(NextGaussian(random) * 0.07);
            var price = basePrice * conditionFactor * typeFactor * noise;

            listings.Add(Create(query, product, i, $"{title} – {DescribeType(type)}", price, type, condition, seller, today.AddDays(-random.Next(0, 75)), storage));
        }

        // Deliberately "dirty" data points that the valuation engine has to handle.
        listings.Add(Create(query, product, 900, $"{title} – Liebhaberpreis", basePrice * 2.1, PricePointType.ActiveListing, ItemCondition.VeryGood, SellerType.Private, today.AddDays(-3), storage));
        listings.Add(Create(query, product, 901, $"{title} – Schnäppchen?", basePrice * 0.4, PricePointType.ActiveListing, ItemCondition.Good, SellerType.Private, today.AddDays(-5), storage));
        listings.Add(Create(query, product, 902, $"Hülle für {product.Model}", 15 + random.Next(0, 20), PricePointType.ActiveListing, ItemCondition.New, SellerType.Private, today.AddDays(-2), null) with { IsAccessoryOnly = true });
        listings.Add(Create(query, product, 903, $"{title} defekt", basePrice * 0.45, PricePointType.Sold, ItemCondition.Defective, SellerType.Private, today.AddDays(-10), storage) with { IsDefective = true });
        listings.Add(listings[0]);
        listings.Add(Create(query, product, 904, $"{product.Model} – Neupreis", basePrice * 1.6, PricePointType.New, ItemCondition.New, SellerType.Commercial, today.AddDays(-1), storage));

        var otherStorage = product.StorageOptionsGb.Where(option => option != storage).Take(2).ToArray();
        foreach (var other in otherStorage)
        {
            var otherPrice = (double)product.SimulationAnchorPriceEur * StorageFactor(product, other);
            listings.Add(Create(query, product, 910 + other, $"{product.Model} {other} GB – Verkauf", otherPrice, PricePointType.Sold, ItemCondition.VeryGood, SellerType.Private, today.AddDays(-7), other));
        }

        return listings;
    }

    private static ComparableListing Create(
        MarketDataQuery query,
        CatalogProduct product,
        int index,
        string title,
        double price,
        PricePointType type,
        ItemCondition condition,
        SellerType seller,
        DateTimeOffset observedAt,
        int? storage) => new()
    {
        Source = ProviderName,
        ExternalId = string.Create(CultureInfo.InvariantCulture, $"sim-{query.VariantKey}-{index}"),
        Title = $"[SIMULIERT] {title}",
        Price = RoundPrice(price, seller),
        ShippingCost = type == PricePointType.Sold ? 6.99m : null,
        Currency = "EUR",
        Region = "DE",
        PriceType = type,
        Condition = condition,
        SellerType = seller,
        ObservedAt = observedAt,
        Url = null,
        CatalogId = product.Id,
        StorageGb = storage,
        IsSimulated = true,
    };

    private static decimal RoundPrice(double price, SellerType seller)
    {
        if (seller == SellerType.Commercial)
        {
            return (decimal)(Math.Max(1, Math.Round(price / 10) * 10) - 1);
        }

        return price < 50 ? (decimal)Math.Round(price) : (decimal)(Math.Round(price / 5) * 5);
    }

    private static double StorageFactor(CatalogProduct product, int? storage)
    {
        if (storage is null || product.BaseStorageGb is not { } baseStorage || baseStorage <= 0)
        {
            return 1;
        }

        return Math.Pow(product.SimulationStorageStepFactor, Math.Log2(storage.Value / (double)baseStorage));
    }

    private static (ItemCondition, double) PickCondition(Random random)
    {
        var roll = random.NextDouble();
        var cumulative = 0.0;
        foreach (var (condition, probability, factor) in Conditions)
        {
            cumulative += probability;
            if (roll < cumulative)
            {
                return (condition, factor);
            }
        }

        return (ItemCondition.Good, 0.93);
    }

    private static string DescribeType(PricePointType type) => type switch
    {
        PricePointType.Sold => "Verkauft",
        PricePointType.ActiveListing => "Angebot",
        PricePointType.Dealer => "Händler",
        PricePointType.Refurbished => "Refurbished",
        _ => "Neu",
    };

    private static double NextGaussian(Random random)
    {
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    /// <summary>FNV-1a hash: stable across processes, unlike <see cref="string.GetHashCode()"/>.</summary>
    private static int StableSeed(string value)
    {
        unchecked
        {
            var hash = 2166136261;
            foreach (var b in Encoding.UTF8.GetBytes(value))
            {
                hash ^= b;
                hash *= 16777619;
            }

            return (int)(hash & 0x7FFFFFFF);
        }
    }
}
