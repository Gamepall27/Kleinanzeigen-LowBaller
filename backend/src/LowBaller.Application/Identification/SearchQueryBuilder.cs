using System.Text.RegularExpressions;

namespace LowBaller.Application.Identification;

/// <summary>
/// Derives a marketplace search phrase from a listing title for products that are not in the catalog.
/// Filler words ("verkaufe", "top Zustand", "inkl. OVP") are removed, product words are kept in their original spelling.
/// </summary>
public static partial class SearchQueryBuilder
{
    private static readonly HashSet<string> StopWords =
    [
        // Selling phrases
        "verkaufe", "verkauf", "biete", "abzugeben", "privatverkauf", "angebot", "schnaeppchen", "guenstig", "preis",
        "festpreis", "vb", "vhb", "np", "neupreis", "euro", "eur", "nur", "abholung", "versand", "tausch", "tauschen",
        "sofort", "dringend", "reserviert", "kostenlos", "gratis", "rechnung", "garantie", "gewaehrleistung",
        // Condition
        "top", "zustand", "topzustand", "neu", "neuwertig", "neuwertiger", "wie", "gebraucht", "sehr", "gut", "guter",
        "gutem", "gepflegt", "gepflegter", "wenig", "benutzt", "kaum", "unbenutzt", "original", "originalverpackung",
        "ovp", "voll", "funktionsfaehig", "einwandfrei", "makellos", "tadellos", "super", "mega", "hammer", "selten",
        "neuzustand",
        // Glue words
        "mit", "ohne", "und", "oder", "inkl", "inklusive", "plus", "fuer", "fur", "von", "der", "die", "das", "den",
        "dem", "ein", "eine", "einen", "im", "in", "am", "an", "auf", "aus", "bei", "zum", "zur", "zu", "als", "auch",
        "noch", "nicht", "kein", "keine", "ich", "wir", "sie", "es", "ist", "sind", "the", "and", "with", "for",
        "set", "stueck", "stk", "x",
    ];

    /// <summary>Builds a search phrase or returns null when the title carries too little product information.</summary>
    public static string? FromTitle(string? title, string? manufacturer, int maxWords)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var words = new List<string>();
        foreach (Match match in WordRegex().Matches(title))
        {
            var word = match.Value.Trim('-', '.', '/');
            var normalized = TextNormalizer.Normalize(word);
            var isVariant = normalized is "plus" or "super" && words.Count > 0 && words[^1].Any(char.IsDigit);
            if (normalized.Length == 0 || (IsNoise(normalized) && !isVariant))
            {
                continue;
            }

            if (!words.Contains(word, StringComparer.OrdinalIgnoreCase))
            {
                words.Add(word);
            }

            if (words.Count >= maxWords)
            {
                break;
            }
        }

        if (!string.IsNullOrWhiteSpace(manufacturer)
            && !words.Any(word => TextNormalizer.Normalize(word) == TextNormalizer.Normalize(manufacturer)))
        {
            words.Insert(0, manufacturer.Trim());
            if (words.Count > maxWords)
            {
                words.RemoveAt(words.Count - 1);
            }
        }

        // One generic word ("Sofa", "Fahrrad") is not enough to find comparable items.
        var informative = words.Count >= 2 || words.Any(word => word.Any(char.IsDigit) && word.Any(char.IsLetter));
        return informative ? string.Join(' ', words) : null;
    }

    /// <summary>True for filler words that never identify a product.</summary>
    public static bool IsStopWord(string normalizedToken) => StopWords.Contains(normalizedToken);

    private static bool IsNoise(string normalized)
    {
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return tokens.All(StopWords.Contains);
    }

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}\-\./+]*", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();
}
