using System.Globalization;
using System.Text;

namespace LowBaller.Application.Identification;

/// <summary>
/// Normalises free text into comparable lowercase tokens.
/// "iPhone15Pro 256GB" becomes ["iphone", "15", "pro", "256", "gb"].
/// The same normalisation is applied to catalog aliases, so both sides stay consistent.
/// </summary>
public static class TextNormalizer
{
    /// <summary>Token that marks a sentence or list boundary. Negations never reach across it.</summary>
    public const string Boundary = "|";

    public static string Normalize(string? text) => Normalize(text, keepBoundaries: false);

    /// <param name="text">Input text.</param>
    /// <param name="keepBoundaries">Emit <see cref="Boundary"/> tokens for sentence punctuation and line breaks.</param>
    public static string Normalize(string? text, bool keepBoundaries)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var lowered = ReplaceGermanCharacters(text.ToLowerInvariant());
        var builder = new StringBuilder(lowered.Length + 16);
        var previous = ' ';

        var decomposed = lowered.Normalize(NormalizationForm.FormD);
        for (var index = 0; index < decomposed.Length; index++)
        {
            var raw = decomposed[index];
            if (CharUnicodeInfo.GetUnicodeCategory(raw) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var current = raw;
            if (keepBoundaries && IsBoundary(decomposed, index))
            {
                builder.Append(" | ");
                previous = ' ';
                continue;
            }

            if (current == '+')
            {
                // "S24+" is a model variant, "PS5 + Controller" lists an included extra.
                builder.Append(char.IsLetterOrDigit(previous) ? " plus " : " und ");
                previous = ' ';
                continue;
            }

            if (!char.IsLetterOrDigit(current))
            {
                current = ' ';
            }

            var boundary = (char.IsLetter(previous) && char.IsDigit(current)) ||
                           (char.IsDigit(previous) && char.IsLetter(current));
            if (boundary)
            {
                builder.Append(' ');
            }

            if (current != ' ' || previous != ' ')
            {
                builder.Append(current);
            }

            previous = current;
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string[] Tokenize(string? text) =>
        Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Tokenises and keeps sentence boundaries, for feature detection with negation handling.</summary>
    public static string[] TokenizeWithBoundaries(string? text) =>
        Normalize(text, keepBoundaries: true).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsBoundary(string text, int index)
    {
        var c = text[index];
        if (c is '\n' or '!' or '?' or ';' or ',')
        {
            return true;
        }

        // A dot ends a sentence unless it sits inside a number ("1.000", "2.5").
        return c == '.' && (index + 1 >= text.Length || !char.IsDigit(text[index + 1]));
    }

    /// <summary>Lowercases and replaces umlauts but keeps punctuation such as '%'.</summary>
    public static string Simplify(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : ReplaceGermanCharacters(text.ToLowerInvariant());

    private static string ReplaceGermanCharacters(string text) => text
        .Replace("ä", "ae", StringComparison.Ordinal)
        .Replace("ö", "oe", StringComparison.Ordinal)
        .Replace("ü", "ue", StringComparison.Ordinal)
        .Replace("ß", "ss", StringComparison.Ordinal);
}
