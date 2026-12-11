using LowBaller.Application.Identification;

namespace LowBaller.UnitTests.Identification;

public sealed class TextNormalizerTests
{
    [Theory]
    [InlineData("iPhone15Pro 256GB", "iphone 15 pro 256 gb")]
    [InlineData("Galaxy S24+", "galaxy s 24 plus")]
    [InlineData("PS5 + Controller", "ps 5 und controller")]
    [InlineData("Größe: Weiß", "groesse weiss")]
    [InlineData("  RTX-3080   Ti!! ", "rtx 3080 ti")]
    [InlineData("i5-12400F", "i 5 12400 f")]
    [InlineData("", "")]
    public void Normalizes_text(string input, string expected) => Assert.Equal(expected, TextNormalizer.Normalize(input));

    [Theory]
    [InlineData("iphone", "iphnoe", true)]
    [InlineData("galaxy", "galaxi", true)]
    [InlineData("13", "14", false)]
    [InlineData("pro", "pre", false)]
    public void Fuzzy_token_similarity(string expected, string actual, bool matches) =>
        Assert.Equal(matches, FuzzyMatcher.TokenSimilarity(expected, actual) > 0);

    [Fact]
    public void Levenshtein_distance() => Assert.Equal(3, FuzzyMatcher.LevenshteinDistance("kitten", "sitting"));
}
