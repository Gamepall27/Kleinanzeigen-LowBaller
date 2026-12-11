using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Anthropic.Models.Beta.Messages;
using LowBaller.Application.Abstractions;
using LowBaller.Application.MarketData;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using Microsoft.Extensions.Logging;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Collects comparable prices with Claude and Anthropic's web search tool. Claude reports each price together with
/// the page it saw it on. Only prices whose URL actually appeared in the web search results of the same request are
/// kept, so the model cannot invent sources. All data points are flagged <see cref="ComparableListing.IsAiCollected"/>
/// and the UI labels the result as AI-assisted.
/// </summary>
public sealed partial class AnthropicWebResearchMarketDataProvider(
    AnthropicGateway gateway,
    TimeProvider timeProvider,
    ILogger<AnthropicWebResearchMarketDataProvider> logger) : IMarketDataProvider
{
    public const string ProviderName = "KI-Websuche (Claude)";
    private const string ReportToolName = "report_price_points";
    private const int MaxContinuations = 3;
    private const int MaxPricePoints = 40;
    private const double MaxUnconfirmedSimilarity = 0.85;

    private static readonly string[] PriceTypes = ["sold", "active_listing", "dealer", "refurbished", "new"];
    private static readonly string[] Conditions = ["Unknown", "New", "LikeNew", "VeryGood", "Good", "Acceptable", "Defective"];

    private const string SystemPrompt = """
        You research the current second-hand market value of a product in Germany for a price comparison tool.
        Use the web search tool to find concrete prices: completed sales (e.g. eBay "verkaufte Artikel"), current used
        offers on marketplaces, refurbished offers (e.g. Back Market, rebuy) and dealer prices. Prefer German sources
        and prices in EUR. Search a few times with different phrasings if the first results are thin.

        If exact matches are rare (or the product is only described by its specs, e.g. a laptop without model
        number), also report comparable products: the same model with another configuration, or other models with
        similar specs and age (CPU, GPU, RAM, storage, display size). Rate how comparable each one is.

        Then call the report_price_points tool exactly once with every concrete price you found:
        - url: the exact URL of the search result where you saw the price. Never construct or guess URLs.
        - title: the item or page title as shown.
        - price_eur: the price in EUR as a number. Skip prices in other currencies.
        - price_type: sold, active_listing, dealer, refurbished or new.
        - condition: the stated condition if visible, else Unknown.
        - observed_date: YYYY-MM-DD if the result shows a date (e.g. sale date), else null.
        - similarity: 1.0 for exactly the searched product, 0.7-0.9 for the same model in another configuration,
          0.4-0.7 for other products with similar specs, below 0.4 if barely comparable.
        Only report prices you actually saw in the search results. Do not estimate or average. Never report accessories,
        spare parts or defective items unless the searched product is defective. If you found nothing usable, report an empty list.
        """;

    public string Name => ProviderName;

    public bool IsSimulated => false;

    public bool IsEnabled => gateway.Options.IsConfigured && gateway.Options.EnableWebResearch;

    public bool SupportsDynamicProducts => true;

    public TimeSpan? Timeout => gateway.Options.WebResearchBudget;

    public async Task<MarketDataResult> GetComparablesAsync(MarketDataQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var messages = new List<BetaMessageParam> { new BetaUserMessageParam { Content = DescribeQuery(query) } };
        var sources = new HashSet<string>(StringComparer.Ordinal);
        BetaToolUseBlock? report = null;

        for (var turn = 0; turn <= MaxContinuations && report is null; turn++)
        {
            var response = await gateway.CreateAsync(CreateParameters(messages), cancellationToken).ConfigureAwait(false);
            CollectSourceUrls(response, sources);
            report = response.Content
                .Select(block => block.TryPickToolUse(out var toolUse) ? toolUse : null)
                .FirstOrDefault(toolUse => toolUse?.Name == ReportToolName);

            if (response.StopReason == "refusal")
            {
                return new MarketDataResult { ProviderName = Name, Listings = [], Error = "Anfrage von der KI abgelehnt" };
            }

            // Server-side tools can pause a long turn; resending the conversation lets Claude continue.
            if (report is null && response.StopReason != "pause_turn")
            {
                break;
            }

            messages.Add(new BetaAssistantMessageParam { Content = response.Content.Select(block => new BetaContentBlockParam(block.Json)).ToList() });
        }

        if (report is null)
        {
            Log.NoReport(logger, query.VariantKey);
            return new MarketDataResult { ProviderName = Name, Listings = [] };
        }

        var points = report.Input.TryGetValue("price_points", out var reported) ? reported : default;
        var listings = ToComparables(query, points, sources, timeProvider.GetUtcNow(), out var rejected);
        if (rejected > 0)
        {
            Log.Rejected(logger, rejected, query.VariantKey);
        }

        return new MarketDataResult { ProviderName = Name, Listings = listings };
    }

    internal static List<ComparableListing> ToComparables(
        MarketDataQuery query,
        JsonElement points,
        IReadOnlySet<string> sources,
        DateTimeOffset now,
        out int rejected)
    {
        rejected = 0;
        var listings = new List<ComparableListing>();
        if (points.ValueKind != JsonValueKind.Array)
        {
            return listings;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var point in points.EnumerateArray().Take(MaxPricePoints))
        {
            var url = GetString(point, "url");
            var title = GetString(point, "title");
            if (url is null || title is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !sources.Contains(NormalizeUrl(uri)))
            {
                rejected++;
                continue;
            }

            if (!point.TryGetProperty("price_eur", out var priceElement) || priceElement.ValueKind != JsonValueKind.Number
                || !priceElement.TryGetDecimal(out var price) || price <= 0)
            {
                rejected++;
                continue;
            }

            var priceType = GetString(point, "price_type") switch
            {
                "sold" => PricePointType.Sold,
                "dealer" => PricePointType.Dealer,
                "refurbished" => PricePointType.Refurbished,
                "new" => PricePointType.New,
                _ => PricePointType.ActiveListing,
            };

            // Several prices can legitimately come from one page (e.g. a list of sold items).
            if (!seen.Add($"{NormalizeUrl(uri)}|{price}|{title}"))
            {
                continue;
            }

            var observedAt = DateOnly.TryParseExact(GetString(point, "observed_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && date.ToDateTime(TimeOnly.MinValue) <= now.UtcDateTime
                    ? new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
                    : now.AddDays(priceType == PricePointType.Sold ? -30 : 0);

            var classification = ComparableTitleClassifier.Classify(query, title);
            var aiSimilarity = point.TryGetProperty("similarity", out var similarityElement) && similarityElement.ValueKind == JsonValueKind.Number
                ? Math.Clamp(similarityElement.GetDouble(), 0, 1)
                : 0;

            // The title check confirms exact matches; for related items the model's rating is used, capped below 1.
            var similarity = classification.MatchesProduct ? 1.0 : Math.Max(classification.Similarity, Math.Min(aiSimilarity, MaxUnconfirmedSimilarity));
            var condition = Enum.TryParse<ItemCondition>(GetString(point, "condition"), out var parsed) ? parsed : ItemCondition.Unknown;
            listings.Add(new ComparableListing
            {
                Source = ProviderName,
                ExternalId = Hash($"{uri}|{price}|{title}"),
                Title = title.Length > 200 ? title[..200] : title,
                Price = decimal.Round(price, 2),
                Currency = "EUR",
                PriceType = priceType,
                Condition = condition,
                SellerType = priceType is PricePointType.Dealer or PricePointType.Refurbished ? SellerType.Commercial : SellerType.Unknown,
                ObservedAt = observedAt,
                Url = uri,
                CatalogId = classification.MatchesProduct ? query.CatalogId : null,
                Similarity = Math.Round(similarity, 3),
                StorageGb = classification.StorageGb,
                IsAccessoryOnly = classification.IsAccessoryOnly,
                IsDefective = classification.IsDefective || condition == ItemCondition.Defective,
                IsAiCollected = true,
            });
        }

        return listings;
    }

    internal static string NormalizeUrl(Uri uri) =>
        uri.GetLeftPart(UriPartial.Query).TrimEnd('/').ToUpperInvariant();

    private MessageCreateParams CreateParameters(List<BetaMessageParam> messages) => new()
    {
        Model = gateway.Options.Model,
        MaxTokens = 16000,
        Betas = [AnthropicGateway.FallbackBeta],
        Fallbacks = new Default(),
        OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
        System = new List<BetaTextBlockParam> { new() { Text = SystemPrompt } },
        Tools =
        [
            new BetaToolUnion(new BetaWebSearchTool20250305
            {
                MaxUses = gateway.Options.MaxWebSearches,
                BlockedDomains = gateway.Options.BlockedDomains.Count > 0 ? gateway.Options.BlockedDomains : null,
                UserLocation = new BetaUserLocation { Country = "DE" },
            }),
            new BetaToolUnion(new BetaTool
            {
                Name = ReportToolName,
                Description = "Report the concrete prices found in the web search results, each with the exact source URL.",
                InputSchema = new InputSchema
                {
                    Properties = ReportProperties,
                    Required = ["price_points"],
                },
            }),
        ],
        Messages = messages,
    };

    private static string DescribeQuery(MarketDataQuery query)
    {
        var builder = new StringBuilder("Product: ").Append(query.SearchQuery);
        if (query.StorageGb is { } storage)
        {
            builder.Append(CultureInfo.InvariantCulture, $" ({storage} GB)");
        }

        if (query.Category != ProductCategory.Unknown)
        {
            builder.Append(CultureInfo.InvariantCulture, $"\nCategory: {query.Category}");
        }

        builder.Append("\nFind current used-market prices in Germany and report them.");
        return builder.ToString();
    }

    /// <summary>Collects every URL that appeared in a web search result of the response.</summary>
    private static void CollectSourceUrls(BetaMessage response, HashSet<string> sources)
    {
        foreach (var block in response.Content)
        {
            if (!block.TryPickWebSearchToolResult(out var result))
            {
                continue;
            }

            using var document = JsonDocument.Parse(JsonSerializer.Serialize(result));
            CollectUrls(document.RootElement, sources);
        }
    }

    private static void CollectUrls(JsonElement element, HashSet<string> sources)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.NameEquals("url") && property.Value.ValueKind == JsonValueKind.String
                        && Uri.TryCreate(property.Value.GetString(), UriKind.Absolute, out var uri))
                    {
                        sources.Add(NormalizeUrl(uri));
                    }
                    else
                    {
                        CollectUrls(property.Value, sources);
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectUrls(item, sources);
                }

                break;
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static string Hash(string value) =>
        "web-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..24];

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Web research returned no price report for {VariantKey}")]
        public static partial void NoReport(ILogger logger, string variantKey);

        [LoggerMessage(Level = LogLevel.Information, Message = "Web research: {Rejected} price points without verifiable source dropped for {VariantKey}")]
        public static partial void Rejected(ILogger logger, int rejected, string variantKey);
    }

    private static readonly Dictionary<string, JsonElement> ReportProperties = new()
    {
        ["price_points"] = JsonSerializer.SerializeToElement(new
        {
            type = "array",
            items = new
            {
                type = "object",
                additionalProperties = false,
                required = new[] { "url", "title", "price_eur", "price_type", "condition", "observed_date", "similarity" },
                properties = new Dictionary<string, object>
                {
                    ["url"] = new { type = "string" },
                    ["title"] = new { type = "string" },
                    ["price_eur"] = new { type = "number" },
                    ["price_type"] = new { type = "string", @enum = PriceTypes },
                    ["condition"] = new { type = "string", @enum = Conditions },
                    ["observed_date"] = new { type = new[] { "string", "null" } },
                    ["similarity"] = new { type = "number" },
                },
            },
        }),
    };
}
