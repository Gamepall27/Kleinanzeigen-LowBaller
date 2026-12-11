using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using LowBaller.Application.Abstractions;
using LowBaller.Application.Identification;

namespace LowBaller.Infrastructure.MarketData.Ebay;

/// <summary>
/// In-process stand-in for the eBay Browse API, for testing without eBay credentials (<c>EBAY_FAKE_API=true</c>).
/// It answers the same two calls with the same wire format as eBay: the OAuth client-credentials token
/// (<c>POST /identity/v1/oauth2/token</c>) and the item search (<c>GET /buy/browse/v1/item_summary/search</c>),
/// including 401 for a missing token. The real <see cref="EbayBrowseMarketDataProvider"/> runs unchanged on top,
/// so request building, authentication, parsing and title classification are exercised end to end.
/// Requests never leave the process. All items are SIMULATED: deterministic per search text and day, with
/// typical noise (accessories, a defective device, an outlier, refurbished offers).
/// </summary>
internal sealed class FakeEbayApiHandler(IProductCatalog catalog, TimeProvider timeProvider) : HttpMessageHandler
{
    public const string AccessToken = "SIMULATED-EBAY-TOKEN";

    private static readonly (string ConditionId, string Condition, double Factor, double Weight)[] Conditions =
    [
        ("1500", "Neu: Sonstige (siehe Artikelbeschreibung)", 1.08, 0.08),
        ("2010", "Hervorragend - Refurbished", 1.05, 0.10),
        ("3000", "Gebraucht", 0.92, 0.32),
        ("4000", "Sehr gut", 0.98, 0.25),
        ("5000", "Gut", 0.9, 0.17),
        ("6000", "Akzeptabel", 0.8, 0.08),
    ];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;

        if (request.Method == HttpMethod.Post && path.EndsWith("/identity/v1/oauth2/token", StringComparison.Ordinal))
        {
            return Task.FromResult(request.Headers.Authorization?.Scheme == "Basic"
                ? Json(HttpStatusCode.OK, new { access_token = AccessToken, expires_in = 7200, token_type = "Application Access Token" })
                : Json(HttpStatusCode.Unauthorized, new { error = "invalid_client", error_description = "client authentication failed" }));
        }

        if (request.Method == HttpMethod.Get && path.EndsWith("/buy/browse/v1/item_summary/search", StringComparison.Ordinal))
        {
            if (request.Headers.Authorization is not { Scheme: "Bearer", Parameter: AccessToken })
            {
                return Task.FromResult(Json(HttpStatusCode.Unauthorized, new
                {
                    errors = new[] { new { errorId = 1001, domain = "OAuth", category = "REQUEST", message = "Invalid access token" } },
                }));
            }

            var query = HttpUtility.ParseQueryString(request.RequestUri!.Query);
            var limit = int.TryParse(query["limit"], CultureInfo.InvariantCulture, out var parsed) ? Math.Clamp(parsed, 1, 200) : 50;
            return Task.FromResult(Json(HttpStatusCode.OK, Search(query["q"] ?? string.Empty, limit, request.RequestUri)));
        }

        return Task.FromResult(Json(HttpStatusCode.NotFound, new
        {
            errors = new[] { new { errorId = 2002, domain = "ACCESS", category = "REQUEST", message = "Resource not found" } },
        }));
    }

    internal object Search(string searchText, int limit, Uri requestUri)
    {
        var text = searchText.Trim();
        var now = timeProvider.GetUtcNow();
        var random = new Random(StableSeed($"{text.ToUpperInvariant()}|{now.UtcDateTime:yyyy-MM-dd}"));
        var anchor = AnchorPrice(text);
        var items = new List<object>();
        var computer = DeviceSpecExtractor.Describe(text);

        if (text.Length > 0 && (computer.Specs.HasProcessorOrGraphics || computer.ModelLine is not null))
        {
            AddComputers(text, computer, limit, random, now, items);
        }
        else if (text.Length > 0)
        {
            var count = Math.Min(limit, 14 + random.Next(0, 9));
            for (var i = 0; i < count; i++)
            {
                var (conditionId, condition, factor, _) = PickCondition(random);
                var price = anchor * factor * (0.88 + random.NextDouble() * 0.24);
                var title = (i % 4) switch
                {
                    0 => text,
                    1 => $"{text} - {condition}",
                    2 => $"{text} mit OVP und Rechnung",
                    _ => $"{text} gebraucht, voll funktionsfähig",
                };
                items.Add(Item(text, i, title, price, conditionId, condition, random, now));
            }

            // Typical noise of a real search: accessories, a defective device and an overpriced outlier.
            var noise = new (string Title, double Price, string ConditionId, string Condition)[]
            {
                ($"Ladekabel Netzteil passend für {text}", Math.Max(8, anchor * 0.06), "1000", "Neu"),
                ($"Schutzhülle Tasche für {text}", Math.Max(6, anchor * 0.04), "1000", "Neu"),
                ($"{text} defekt für Bastler", anchor * 0.35, "7000", "Als Ersatzteil / defekt"),
                ($"{text} Sammlerzustand", anchor * 1.9, "1500", "Neu: Sonstige (siehe Artikelbeschreibung)"),
            };
            for (var i = 0; i < noise.Length && items.Count < limit; i++)
            {
                var (title, price, conditionId, condition) = noise[i];
                items.Add(Item(text, 100 + i, title, price, conditionId, condition, random, now));
            }
        }

        return new
        {
            href = requestUri.ToString(),
            total = items.Count,
            limit,
            offset = 0,
            itemSummaries = items,
            warnings = new[] { new { errorId = 0, domain = "SIMULATION", category = "REQUEST", message = "Simulated data, not real eBay offers." } },
        };
    }

    private static readonly (string Brand, string Line)[] LaptopModels =
    [
        ("MSI", "Katana GF66"), ("MSI", "Thin GF63"), ("MSI", "Cyborg 15"), ("Lenovo", "Legion 5"), ("Lenovo", "LOQ 15"),
        ("Lenovo", "IdeaPad Gaming 3"), ("ASUS", "TUF Gaming F15"), ("ASUS", "ROG Strix G15"), ("Acer", "Nitro 5"),
        ("HP", "Victus 15"), ("HP", "Omen 16"), ("Dell", "G15"), ("Gigabyte", "G5"), ("Medion", "Erazer Crawler"),
    ];

    private static readonly (string Gpu, double Score)[] Gpus =
    [
        ("GTX 1650", 30), ("RTX 2050", 32), ("RTX 3050", 45), ("RTX 3050 Ti", 50), ("RTX 2060", 52), ("RTX 4050", 66),
        ("RTX 3060", 68), ("RTX 4060", 78), ("RTX 3070", 82), ("RTX 4070", 88),
    ];

    private static readonly (string Cpu, double Score)[] Cpus =
    [
        ("i5-10300H", 34), ("i5-11400H", 38), ("i5-12450H", 50), ("i7-11800H", 51), ("i5-12500H", 50), ("i7-12700H", 63),
        ("i5-13420H", 54), ("i7-13620H", 67), ("Ryzen 5 5600H", 46), ("Ryzen 7 5800H", 59), ("Ryzen 7 7735HS", 63),
    ];

    /// <summary>
    /// Laptop offers for a model search ("MSI Katana GF66": that model in several configurations) or a component search
    /// ("Laptop RTX 3050 i5": many brands with that or a neighbouring graphics card). Prices follow the components:
    /// about 120 EUR plus 9.5 EUR per performance point, so stronger devices cost more, as on the real market.
    /// </summary>
    private static void AddComputers(string text, DeviceDescription target, int limit, Random random, DateTimeOffset now, List<object> items)
    {
        var gpuIndex = target.Specs.Gpu is { } targetGpu
            ? Math.Max(0, Array.FindIndex(Gpus, g => targetGpu.EndsWith(g.Gpu, StringComparison.OrdinalIgnoreCase)))
            : 2;
        var count = Math.Min(limit, 16 + random.Next(0, 8));
        for (var i = 0; i < count; i++)
        {
            var (brand, line) = target.ModelLine is { } modelLine
                ? (target.Brand ?? "MSI", modelLine)
                : LaptopModels[random.Next(LaptopModels.Length)];
            // Model searches show other configurations of the model; component searches mostly the same graphics card.
            var step = target.ModelLine is not null ? random.Next(-1, 3) : random.Next(0, 10) switch { < 6 => 0, < 8 => 1, _ => -1 };
            var (gpu, gpuScore) = Gpus[Math.Clamp(gpuIndex + step, 0, Gpus.Length - 1)];
            var (cpu, cpuScore) = PickCpu(target.Specs.Cpu, random);
            var ram = random.Next(0, 4) == 0 ? 8 : random.Next(0, 4) == 0 ? 32 : 16;
            var storage = random.Next(0, 3) == 0 ? "1TB" : "512GB";
            var performance = (0.6 * gpuScore) + (0.4 * cpuScore);
            var (conditionId, condition, factor, _) = PickCondition(random);
            var price = (120 + performance * 9.5) * Math.Pow(ram / 16.0, 0.12) * factor * (0.9 + random.NextDouble() * 0.2);
            var title = (i % 3) switch
            {
                0 => $"{brand} {line} Gaming Laptop {cpu} {gpu} {ram}GB RAM {storage} SSD",
                1 => $"{brand} {line} 15,6 Zoll {cpu} / {gpu} / {ram} GB / {storage}",
                _ => $"Gaming Notebook {brand} {line} - {gpu}, {cpu}, {ram}GB RAM - {condition}",
            };
            items.Add(Item(text, i, title, price, conditionId, condition, random, now));
        }

        var anchor = 120 + (((0.6 * Gpus[gpuIndex].Score) + 20) * 9.5);
        (string Title, double Price, string ConditionId, string Condition)[] noise =
        [
            ($"Netzteil Ladegerät 180W für {text}", 35, "1000", "Neu"),
            ($"{text} defekt Display gebrochen für Bastler", anchor * 0.35, "7000", "Als Ersatzteil / defekt"),
        ];
        for (var i = 0; i < noise.Length && items.Count < limit; i++)
        {
            var (title, price, conditionId, condition) = noise[i];
            items.Add(Item(text, 100 + i, title, price, conditionId, condition, random, now));
        }

        static (string, double) PickCpu(string? target, Random random)
        {
            var tier = target is null ? null : DeviceSpecExtractor.ShortCpu(target);
            var candidates = tier is null ? Cpus : Cpus.Where(c => c.Cpu.StartsWith(tier, StringComparison.OrdinalIgnoreCase)).ToArray();
            candidates = candidates.Length > 0 ? candidates : Cpus;
            return candidates[random.Next(candidates.Length)];
        }
    }

    private static object Item(string text, int index, string title, double price, string conditionId, string condition, Random random, DateTimeOffset now)
    {
        var id = $"SIM{(uint)StableSeed(text.ToUpperInvariant()) % 1_000_000_000:000000000}{index:000}";
        var shipping = random.Next(0, 3) == 0 ? 0 : 4.99 + random.Next(0, 3) * 2;
        return new
        {
            itemId = $"v1|{id}|0",
            title,
            price = Money(price),
            itemHref = $"https://api.ebay.com/buy/browse/v1/item/v1%7C{id}%7C0",
            // No itemWebUrl: the items do not exist, and a link would make simulated prices look like real offers.
            condition,
            conditionId,
            buyingOptions = new[] { "FIXED_PRICE" },
            itemLocation = new { postalCode = "10*", country = "DE" },
            itemCreationDate = now.AddDays(-random.Next(0, 25)).AddMinutes(-random.Next(0, 1440)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            seller = new { username = "simulation", feedbackPercentage = "99.5", feedbackScore = 1000 + random.Next(0, 5000) },
            shippingOptions = new[] { new { shippingCostType = "FIXED", shippingCost = Money(shipping) } },
        };
    }

    private static object Money(double value) => new { value = value.ToString("0.00", CultureInfo.InvariantCulture), currency = "EUR" };

    private static (string, string, double, double) PickCondition(Random random)
    {
        var roll = random.NextDouble();
        foreach (var entry in Conditions)
        {
            roll -= entry.Weight;
            if (roll <= 0)
            {
                return entry;
            }
        }

        return Conditions[^1];
    }

    /// <summary>
    /// Catalog products use their simulation anchor price; accessories ("PS5 Controller") get a stable price from
    /// 15 to 90 EUR, other texts one from 40 to 800 EUR.
    /// </summary>
    private double AnchorPrice(string text)
    {
        var upper = text.ToUpperInvariant();
        if (ListingFeatureExtractor.IsAccessoryOnly(TextNormalizer.Tokenize(text), 0))
        {
            return 15 + (uint)StableSeed(upper) % 76;
        }

        var product = catalog.Products
            .Where(p => p.SimulationAnchorPriceEur > 0 && upper.Contains(p.Model.ToUpperInvariant(), StringComparison.Ordinal))
            .OrderByDescending(p => p.Model.Length)
            .FirstOrDefault();
        return product is not null ? (double)product.SimulationAnchorPriceEur : 40 + (uint)StableSeed(upper) % 761;
    }

    private static int StableSeed(string value) =>
        BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(value)), 0);

    private static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
    };
}
