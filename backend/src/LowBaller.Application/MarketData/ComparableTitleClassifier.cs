using LowBaller.Application.Identification;
using LowBaller.Domain.MarketData;

namespace LowBaller.Application.MarketData;

/// <summary>Result of checking a marketplace title against the searched product.</summary>
/// <param name="MatchesProduct">The title names the searched product.</param>
/// <param name="Similarity">1 for a match, lower for related products, by share of matching search words.</param>
/// <param name="StorageGb">Storage found in the title.</param>
/// <param name="IsAccessoryOnly">The title offers only an accessory or spare part.</param>
/// <param name="IsDefective">The title mentions a defect.</param>
public sealed record ComparableTitleClassification(bool MatchesProduct, double Similarity, int? StorageGb, bool IsAccessoryOnly, bool IsDefective);

/// <summary>
/// Decides whether a title found by a text search really describes the searched product.
/// Search engines return related items ("iPhone 15 Pro Max" for "iPhone 15 Pro", cases, spare parts);
/// these must not end up as comparables.
/// </summary>
public static class ComparableTitleClassifier
{
    private static readonly HashSet<string> VariantModifiers =
    [
        "pro", "max", "plus", "mini", "ultra", "lite", "fe", "ti", "super", "xt", "xtx", "slim", "digital", "oled", "air",
    ];

    /// <summary>Share of non-numeric search words that must appear in the title.</summary>
    private const double RequiredWordShare = 0.75;

    public static ComparableTitleClassification Classify(MarketDataQuery query, string title)
    {
        ArgumentNullException.ThrowIfNull(query);
        var titleTokens = TextNormalizer.Tokenize(title);
        var titleSet = titleTokens.ToHashSet(StringComparer.Ordinal);
        var queryTokens = SignificantTokens(query.SearchQuery, query.Manufacturer);

        var numeric = queryTokens.Where(token => token.Any(char.IsDigit)).ToArray();
        var words = queryTokens.Where(token => !token.Any(char.IsDigit)).ToArray();
        var matches = queryTokens.Length > 0
            && numeric.All(titleSet.Contains)
            && (words.Length == 0 || words.Count(titleSet.Contains) >= Math.Ceiling(words.Length * RequiredWordShare));

        // "iPhone 15 Pro Max" is a different product than "iPhone 15 Pro".
        var otherVariant = titleTokens.Any(token => VariantModifiers.Contains(token) && !queryTokens.Contains(token));
        matches &= !otherVariant;

        // Related products ("RTX 3070 laptop" for "RTX 3060 laptop") keep a weight according to the shared words.
        var totalWeight = (numeric.Length * 2) + words.Length;
        var matchedWeight = (numeric.Count(titleSet.Contains) * 2) + words.Count(titleSet.Contains);
        var similarity = matches ? 1.0 : totalWeight == 0 ? 0 : 0.85 * matchedWeight / totalWeight * (otherVariant ? 0.7 : 1);

        var storage = ListingFeatureExtractor.DetectStorageValues(titleTokens);
        return new ComparableTitleClassification(
            matches,
            Math.Round(similarity, 3),
            storage.Count > 0 ? storage[0] : null,
            IsAccessoryFor(query, titleTokens, queryTokens),
            ListingFeatureExtractor.DetectDefects(TextNormalizer.TokenizeWithBoundaries(title)).Count > 0);
    }

    /// <summary>
    /// Accessory of the searched product. When the searched product is itself an accessory ("PS5 Controller"), its own
    /// words do not count: "DualSense Controller" is the product, "Ladestation für PS5 Controller" is an accessory of it.
    /// </summary>
    private static bool IsAccessoryFor(MarketDataQuery query, string[] titleTokens, string[] queryTokens)
    {
        var tokens = query.IsAccessory
            ? titleTokens.Select(token => queryTokens.Contains(token) ? "_" : token).ToArray()
            : titleTokens;
        return ListingFeatureExtractor.IsAccessoryOnly(tokens, 0) || IsMadeForProduct(titleTokens, queryTokens);
    }

    /// <summary>"Akku für Dyson V11", "passend für iPhone 15": something made for the product, not the product.</summary>
    private static bool IsMadeForProduct(string[] titleTokens, string[] queryTokens)
    {
        var firstProductToken = Array.FindIndex(titleTokens, queryTokens.Contains);
        var forIndex = Array.FindIndex(titleTokens, token => ForWords.Contains(token));
        return forIndex >= 0 && firstProductToken > forIndex;
    }

    private static readonly HashSet<string> ForWords = ["fuer", "passend", "kompatibel", "for", "compatible"];

    private static string[] SignificantTokens(string searchQuery, string manufacturer)
    {
        var manufacturerTokens = TextNormalizer.Tokenize(manufacturer).ToHashSet(StringComparer.Ordinal);
        var tokens = TextNormalizer.Tokenize(searchQuery);
        var result = new List<string>();
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            var isStorageValue = i + 1 < tokens.Length && tokens[i + 1] is "gb" or "tb" && token.All(char.IsDigit);
            // Variant words like "plus" or "super" identify the model even though they are filler words elsewhere.
            if (token is "gb" or "tb" || isStorageValue || manufacturerTokens.Contains(token)
                || (SearchQueryBuilder.IsStopWord(token) && !VariantModifiers.Contains(token)))
            {
                continue;
            }

            result.Add(token);
        }

        // A search for only the brand would match everything of that brand: fall back to the brand words.
        return result.Count > 0 ? [.. result] : [.. manufacturerTokens];
    }
}
