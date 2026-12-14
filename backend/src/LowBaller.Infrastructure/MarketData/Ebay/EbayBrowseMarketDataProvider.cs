using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LowBaller.Application.Abstractions;
using LowBaller.Application.MarketData;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.MarketData.Ebay;

/// <summary>
/// Real comparables from the official eBay Browse API: current used fixed-price offers on ebay.de.
/// These are asking prices, not sales (completed sales require eBay's restricted Marketplace Insights API).
/// Every item keeps its eBay link. Titles are checked against the searched product; related items are kept
/// with a lower similarity, accessories and spare parts are flagged.
/// </summary>
public sealed class EbayBrowseMarketDataProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<EbayOptions> options,
    TimeProvider timeProvider) : IMarketDataProvider, IDisposable
{
    public const string ProviderName = "eBay";
    public const string SimulatedProviderName = "eBay-Simulation";
    public const string HttpClientName = "ebay";

    // 1500 new other, 2000-2500 refurbished, 3000 used, 4000 very good, 5000 good, 6000 acceptable.
    // New items (1000) and items for parts (7000) are not requested.
    private const string ConditionFilter = "conditionIds:{1500|2000|2010|2020|2030|2500|3000|4000|5000|6000}";

    private readonly EbayOptions _options = options.Value;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _tokenExpiresAt;

    public string Name => _options.UseFakeApi ? SimulatedProviderName : ProviderName;

    public bool IsSimulated => _options.UseFakeApi;

    public bool IsEnabled => _options.IsConfigured;

    public bool SupportsDynamicProducts => true;

    public async Task<MarketDataResult> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var token = await GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        var filter = $"buyingOptions:{{FIXED_PRICE}},{ConditionFilter},priceCurrency:EUR,itemLocationCountry:DE";
        var url = $"{_options.ApiBaseUrl}/buy/browse/v1/item_summary/search" +
                  $"?q={Uri.EscapeDataString(BuildSearchText(query))}&limit={Math.Clamp(_options.ResultLimit, 1, 200)}&filter={Uri.EscapeDataString(filter)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("X-EBAY-C-MARKETPLACE-ID", _options.MarketplaceId);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                _accessToken = null;
            }

            return new MarketDataResult { ProviderName = Name, Listings = [], Error = $"HTTP {(int)response.StatusCode}", IsSimulated = IsSimulated };
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new MarketDataResult
        {
            ProviderName = Name,
            Listings = Parse(query, document.RootElement, timeProvider.GetUtcNow(), IsSimulated),
            IsSimulated = IsSimulated,
        };
    }

    internal static List<ComparableListing> Parse(MarketDataQuery query, JsonElement root, DateTimeOffset now, bool simulated = false)
    {
        var listings = new List<ComparableListing>();
        if (!root.TryGetProperty("itemSummaries", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return listings;
        }

        foreach (var item in items.EnumerateArray())
        {
            var title = GetString(item, "title");
            var itemId = GetString(item, "itemId");
            if (title is null || itemId is null || !TryGetAmount(item, "price", out var price, out var currency))
            {
                continue;
            }

            decimal? shipping = null;
            if (item.TryGetProperty("shippingOptions", out var shippingOptions) && shippingOptions.ValueKind == JsonValueKind.Array)
            {
                foreach (var option in shippingOptions.EnumerateArray())
                {
                    if (TryGetAmount(option, "shippingCost", out var cost, out _))
                    {
                        shipping = cost;
                        break;
                    }
                }
            }

            var conditionId = GetString(item, "conditionId");
            var (condition, priceType) = MapCondition(conditionId);
            var classification = ComparableTitleClassifier.Classify(query, title);
            var observedAt = DateTimeOffset.TryParse(GetString(item, "itemCreationDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var created)
                && created <= now
                    ? created
                    : now;

            listings.Add(new ComparableListing
            {
                Source = simulated ? SimulatedProviderName : ProviderName,
                ExternalId = itemId,
                Title = title,
                Price = price,
                ShippingCost = shipping,
                Currency = currency,
                Region = "DE",
                PriceType = priceType,
                Condition = condition,
                SellerType = priceType == PricePointType.Refurbished ? SellerType.Commercial : SellerType.Unknown,
                // An offer stays online for weeks; it is a current price, so it counts as observed now.
                ObservedAt = observedAt > now.AddDays(-30) ? observedAt : now,
                Url = Uri.TryCreate(GetString(item, "itemWebUrl"), UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps ? link : null,
                CatalogId = classification.MatchesProduct ? query.CatalogId : null,
                Similarity = classification.Similarity,
                StorageGb = classification.StorageGb,
                IsAccessoryOnly = classification.IsAccessoryOnly,
                IsDefective = classification.IsDefective,
                IsSimulated = simulated,
            });
        }

        return listings;
    }

    public void Dispose() => _tokenLock.Dispose();

    private static string BuildSearchText(MarketDataQuery query) =>
        query.StorageGb is { } storage && !query.SearchQuery.Contains("GB", StringComparison.OrdinalIgnoreCase)
            ? $"{query.SearchQuery} {(storage >= 1024 && storage % 1024 == 0 ? $"{storage / 1024} TB" : $"{storage} GB")}"
            : query.SearchQuery;

    private static (ItemCondition, PricePointType) MapCondition(string? conditionId) => conditionId switch
    {
        "1500" => (ItemCondition.LikeNew, PricePointType.ActiveListing),
        "2000" or "2010" or "2020" or "2030" or "2500" => (ItemCondition.VeryGood, PricePointType.Refurbished),
        "4000" => (ItemCondition.VeryGood, PricePointType.ActiveListing),
        "5000" => (ItemCondition.Good, PricePointType.ActiveListing),
        "6000" => (ItemCondition.Acceptable, PricePointType.ActiveListing),
        "7000" => (ItemCondition.Defective, PricePointType.ActiveListing),
        _ => (ItemCondition.Unknown, PricePointType.ActiveListing),
    };

    private static bool TryGetAmount(JsonElement element, string property, out decimal amount, out string currency)
    {
        amount = 0;
        currency = "EUR";
        if (!element.TryGetProperty(property, out var money) || money.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        currency = GetString(money, "currency") ?? "EUR";
        return decimal.TryParse(GetString(money, "value"), NumberStyles.Number, CultureInfo.InvariantCulture, out amount) && amount >= 0;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        await _tokenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_accessToken is not null && timeProvider.GetUtcNow() < _tokenExpiresAt)
            {
                return _accessToken;
            }

            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.ClientId}:{_options.ClientSecret}"));
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.ApiBaseUrl}/identity/v1/oauth2/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["scope"] = "https://api.ebay.com/oauth/api_scope",
                }),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

            using var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"eBay-Anmeldung fehlgeschlagen (HTTP {(int)response.StatusCode}). EBAY_CLIENT_ID/EBAY_CLIENT_SECRET prüfen.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            _accessToken = document.RootElement.GetProperty("access_token").GetString();
            var lifetime = document.RootElement.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 3600;
            _tokenExpiresAt = timeProvider.GetUtcNow().AddSeconds(Math.Max(60, lifetime - 120));
            return _accessToken ?? throw new HttpRequestException("eBay lieferte kein Zugriffstoken.");
        }
        finally
        {
            _tokenLock.Release();
        }
    }
}
