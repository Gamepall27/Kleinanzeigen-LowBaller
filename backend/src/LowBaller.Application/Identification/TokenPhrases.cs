namespace LowBaller.Application.Identification;

/// <summary>
/// Helpers for finding normalised phrases in a token sequence, with simple negation handling.
/// </summary>
internal static class TokenPhrases
{
    private static readonly HashSet<string> NegationWords =
    [
        "kein", "keine", "keinen", "keiner", "keinerlei", "nicht", "ohne", "nie", "niemals", "frei", "no", "not",
    ];

    private static readonly HashSet<string> TrailingNegationWords = ["keine", "nein", "none", "nicht"];

    public static string[] Split(string phrase) => TextNormalizer.Tokenize(phrase);

    /// <summary>Returns every start index at which <paramref name="phrase"/> occurs in <paramref name="tokens"/>.</summary>
    public static IEnumerable<int> FindAll(IReadOnlyList<string> tokens, IReadOnlyList<string> phrase)
    {
        if (phrase.Count == 0 || tokens.Count < phrase.Count)
        {
            yield break;
        }

        for (var i = 0; i <= tokens.Count - phrase.Count; i++)
        {
            var matches = true;
            for (var j = 0; j < phrase.Count; j++)
            {
                if (!string.Equals(tokens[i + j], phrase[j], StringComparison.Ordinal))
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
            {
                yield return i;
            }
        }
    }

    /// <summary>True when the phrase occurs at least once without a negation in front of it.</summary>
    public static bool ContainsAffirmed(IReadOnlyList<string> tokens, IReadOnlyList<string> phrase, int negationWindow = 3) =>
        FindAll(tokens, phrase).Any(index => !IsNegated(tokens, index, phrase.Count, negationWindow));

    public static bool ContainsNegated(IReadOnlyList<string> tokens, IReadOnlyList<string> phrase, int negationWindow = 3) =>
        FindAll(tokens, phrase).Any(index => IsNegated(tokens, index, phrase.Count, negationWindow));

    public static bool IsNegated(IReadOnlyList<string> tokens, int index, int length, int window)
    {
        for (var i = index - 1; i >= Math.Max(0, index - window); i--)
        {
            if (tokens[i] == TextNormalizer.Boundary)
            {
                break;
            }

            if (NegationWords.Contains(tokens[i]))
            {
                return true;
            }
        }

        var after = index + length;
        return after < tokens.Count && TrailingNegationWords.Contains(tokens[after]);
    }
}
