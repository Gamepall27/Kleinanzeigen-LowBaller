namespace LowBaller.Application.Identification;

/// <summary>
/// Token-level fuzzy matching based on the Levenshtein distance.
/// Numbers never match fuzzily, because "iPhone 13" and "iPhone 14" are different products.
/// </summary>
public static class FuzzyMatcher
{
    /// <summary>
    /// Optimal string alignment distance (Levenshtein plus adjacent transpositions, so "iphnoe" → "iphone" costs 1).
    /// </summary>
    public static int LevenshteinDistance(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }

    /// <summary>Returns 1 for an exact match, a value below 1 for an accepted typo, 0 otherwise.</summary>
    public static double TokenSimilarity(string expected, string actual)
    {
        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            return 1;
        }

        if (expected.Any(char.IsDigit) || actual.Any(char.IsDigit))
        {
            return 0;
        }

        var allowed = expected.Length switch
        {
            < 4 => 0,
            < 7 => 1,
            _ => 2,
        };

        if (allowed == 0)
        {
            return 0;
        }

        var distance = LevenshteinDistance(expected, actual);
        return distance <= allowed ? 1 - (distance / (double)(expected.Length + 1)) : 0;
    }
}
