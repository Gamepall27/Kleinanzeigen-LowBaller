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

        if (text.Length > 0)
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
