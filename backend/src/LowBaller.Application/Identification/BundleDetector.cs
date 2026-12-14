using System.Globalization;
using System.Text.RegularExpressions;
using LowBaller.Domain.Products;

namespace LowBaller.Application.Identification;

/// <summary>Rule-based split of a combination offer ("Xbox Series X + TMX Lenkrad + 2 Controller + Spiele").</summary>
/// <param name="MainSegment">Title part that names the main product.</param>
/// <param name="Edition">Special edition of the main product, e.g. "Halo Edition".</param>
/// <param name="Components">Further parts, in title order. Minor extras (case, cable, box) are left out.</param>
public sealed record BundleSplit(string MainSegment, string? Edition, IReadOnlyList<BundleComponent> Components);

/// <summary>
/// Finds the parts of a combination offer in a listing title. The first part is the main product; every further
/// part separated by "+", "&amp;", ",", "und", "mit", "inkl." or "plus" is a bundle component with a quantity
/// ("2 Controller", "2x Controller", "zwei Controller") and a kind. Accessory words without a product name
/// ("2 Controller") are searched together with the main product ("Xbox Series X Controller").
/// </summary>
public static partial class BundleDetector
{
    private static readonly HashSet<string> GameWords = ["spiel", "spiele", "game", "games", "spielesammlung"];

    /// <summary>Extras that are sold with nearly every device and hardly change its value.</summary>
    private static readonly HashSet<string> MinorWords =
    [
        "huelle", "huellen", "case", "cover", "panzerglas", "schutzglas", "schutzfolie", "folie", "kabel", "ladekabel",
        "hdmi", "netzkabel", "stromkabel", "netzteil", "ladegeraet", "ovp", "originalverpackung", "verpackung", "karton",
        "rechnung", "kassenbon", "quittung", "garantie", "anleitung", "bedienungsanleitung", "zubehoer", "standfuss",
        "staender", "tasche", "zustand", "versand", "abholung",
    ];

    /// <summary>Peripherals that, without a product name, belong to the main product ("2 Controller" for a console).</summary>
    private static readonly HashSet<string> PeripheralWords =
    [
        "controller", "gamepad", "gamepads", "joycon", "joycons", "lenkrad", "headset", "kamera", "pedale",
        "fernbedienung", "ladestation", "dock", "dockingstation", "tastatur", "maus", "stift", "pencil",
        "objektiv", "brille",
    ];

    private static readonly Dictionary<string, int> NumberWords = new(StringComparer.Ordinal)
    {
        ["ein"] = 1, ["eine"] = 1, ["einen"] = 1, ["zwei"] = 2, ["drei"] = 3, ["vier"] = 4, ["fuenf"] = 5, ["sechs"] = 6,
    };

    private static readonly HashSet<string> WeakSeparators = ["mit", "inkl", "inklusive", "incl"];

    private static readonly HashSet<string> Colors =
    [
        "schwarz", "weiss", "blau", "rot", "gruen", "gelb", "silber", "gold", "grau", "titan", "rosa", "pink", "lila",
        "violett", "orange", "black", "white", "blue", "red", "green", "silver", "grey", "gray", "midnight", "starlight",
        "space", "graphite", "spacegrau",
    ];

    private static bool IsSpecOrColor(string normalizedWord) =>
        Colors.Contains(normalizedWord) || SpecRegex().IsMatch(normalizedWord)
        || TextNormalizer.Tokenize(normalizedWord) is { Length: > 1 } parts && parts.All(part => Colors.Contains(part) || SpecRegex().IsMatch(part));

    [GeneratedRegex(@"^(?:\d+(?:[.,]\d+)?(?:gb|tb|mb|hz|ghz|zoll|w|mah|mm|cm|kg|g|prozent)?|ram|ssd|hdd|nvme|ddr\d?|gb|tb|akku|prozent|zustand)$", RegexOptions.CultureInvariant)]
    private static partial Regex SpecRegex();

    private static readonly HashSet<string> VariantEditionWords = ["digital", "disc", "standard", "slim", "pro", "lite", "oled", "lcd"];

    /// <param name="title">Listing title.</param>
    /// <param name="mainProductName">Name of the recognised main product, used for its peripherals' search phrase.</param>
    public static BundleSplit Split(string? title, string? mainProductName = null)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return new BundleSplit(string.Empty, null, []);
        }

        // Split keeps the separators (capturing group): [part, separator, part, separator, part ...].
        var pieces = SeparatorRegex().Split(title);
        var main = pieces[0].Trim(' ', '-', '.', ':', '|');
        var extraSegments = new List<(string Text, bool Weak)>();
        for (var i = 1; i + 1 < pieces.Length; i += 2)
        {
            var text = pieces[i + 1].Trim(' ', '-', '.', ':', '|');
            if (text.Length > 0)
            {
                extraSegments.Add((text, WeakSeparators.Contains(TextNormalizer.Normalize(pieces[i]))));
            }
        }

        if (main.Length == 0)
        {
            return new BundleSplit(title.Trim(), null, []);
        }

        // "PS5 Digital 2 Controller": a count followed by a peripheral at the end of the main part.
        var trailing = TrailingPeripheralRegex().Match(main);
        if (trailing.Success && trailing.Index > 0)
        {
            extraSegments.Insert(0, (trailing.Value, false));
            main = main[..trailing.Index].Trim();
        }

        var edition = EditionRegex().Match(main) is { Success: true } match
            && !VariantEditionWords.Contains(TextNormalizer.Normalize(match.Groups["name"].Value))
                ? match.Value.Trim()
                : null;

        var components = new List<BundleComponent>();
        foreach (var (segment, weak) in extraSegments)
        {
            // After "mit"/"inkl." a part often describes the main product ("Laptop mit RTX 3060", "mit beleuchteter
            // Tastatur"): only plain peripherals and games count there.
            if (Classify(segment, mainProductName ?? main, out var isNamed) is { } component
                && (!weak || !isNamed))
            {
                var existing = components.FindIndex(c => c.Name.Equals(component.Name, StringComparison.OrdinalIgnoreCase));
                if (existing < 0)
                {
                    components.Add(component);
                }
            }
        }

        return new BundleSplit(main, edition, components);
    }

    /// <summary>
    /// Separates the text about the main product from further computers of the offer. In "MSI Modern i5-12450H + 16GB RAM
    /// + Lenovo Legion i7-12700H mit RTX 3060" everything from the Lenovo on describes the other device; bare
    /// configuration parts before it belong to the main product.
    /// </summary>
    /// <returns>The other computers' text is null when the title names none after the main part.</returns>
    public static (string Main, string? OtherComputers) SplitComputers(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        foreach (Match separator in SeparatorRegex().Matches(title))
        {
            // After "mit"/"inkl." the main product is described further ("Laptop mit RTX 3060").
            var next = separator.NextMatch();
            var start = separator.Index + separator.Length;
            var segment = title[start..(next.Success ? next.Index : title.Length)];
            if (separator.Index > 0 && !WeakSeparators.Contains(TextNormalizer.Normalize(separator.Groups[1].Value))
                && DeviceSpecExtractor.DescribesComputer(segment) && !DeviceSpecExtractor.IsSpecFragment(segment))
            {
                return (title[..separator.Index], title[start..]);
            }
        }

        return (title, null);
    }

    /// <summary>Describes a single title part; null for minor extras and specs ("OVP", "128GB").</summary>
    public static BundleComponent? DescribePart(string segment) => Classify(segment, segment, out _);

    /// <param name="segment">Title part after a separator.</param>
    /// <param name="mainName">Main product, for the search phrase of plain peripherals.</param>
    /// <param name="isNamed">True for a part with a name of its own, as opposed to "2 Controller" or games.</param>
    private static BundleComponent? Classify(string segment, string mainName, out bool isNamed)
    {
        isNamed = false;
        var words = WordRegex().Matches(segment).Select(m => m.Value.Trim('-', '.', '/')).Where(w => w.Length > 0).ToList();
        var quantity = 1;
        if (words.Count > 0 && ParseQuantity(words[0]) is { } leading)
        {
            quantity = leading;
            words.RemoveAt(0);
        }
        else if (words.Count > 0 && ParseQuantity(words[^1]) is { } trailingCount && words[^1].Contains('x', StringComparison.OrdinalIgnoreCase))
        {
            quantity = trailingCount;
            words.RemoveAt(words.Count - 1);
        }

        var meaningful = words
            .Where(word => TextNormalizer.Normalize(word) is { Length: > 0 } normalized && !SearchQueryBuilder.IsStopWord(normalized))
            .ToList();
        var normalizedWords = meaningful.Select(TextNormalizer.Normalize).ToList();
        if (meaningful.Count == 0 || normalizedWords.All(word => MinorWords.Contains(word) || IsSpecOrColor(word)))
        {
            return null;
        }

        var name = string.Join(' ', words);
        if (normalizedWords.Any(GameWords.Contains))
        {
            var titles = meaningful.Where((_, i) => !GameWords.Contains(normalizedWords[i])).ToList();
            return titles.Count == 0 || titles.All(t => t.Length < 3 && !t.Any(char.IsDigit))
                ? new BundleComponent { Name = name, Quantity = quantity, Kind = BundleComponentKind.Unspecified }
                : new BundleComponent { Name = name, Quantity = quantity, Kind = BundleComponentKind.Game, SearchQuery = string.Join(' ', titles) };
        }

        var nonPeripheral = meaningful.Where((_, i) => !PeripheralWords.Contains(normalizedWords[i]) && !MinorWords.Contains(normalizedWords[i])).ToList();
        if (nonPeripheral.Count == 0 && normalizedWords.Any(PeripheralWords.Contains))
        {
            // "2 Controller": belongs to the main product.
            var mainQuery = SearchQueryBuilder.FromTitle(mainName, null, 6) ?? mainName;
            var peripheral = meaningful.First(word => PeripheralWords.Contains(TextNormalizer.Normalize(word)));
            return new BundleComponent
            {
                Name = name,
                Quantity = quantity,
                Kind = BundleComponentKind.Accessory,
                SearchQuery = $"{PeripheralBaseName(mainQuery)} {peripheral}",
            };
        }

        var query = string.Join(' ', meaningful.Where(word => !MinorWords.Contains(TextNormalizer.Normalize(word))));
        var informative = query.Split(' ').Length >= 2 || query.Any(char.IsDigit);
        isNamed = informative;
        // "Sony DualSense Controller" keeps its own search phrase but is still an accessory: as a product, all
        // controller offers would be excluded from its comparables as "accessory only".
        var kind = normalizedWords.Any(PeripheralWords.Contains) ? BundleComponentKind.Accessory : BundleComponentKind.Product;
        return new BundleComponent
        {
            Name = name,
            Quantity = quantity,
            Kind = informative ? kind : BundleComponentKind.Unspecified,
            SearchQuery = informative ? query : null,
        };
    }

    /// <summary>
    /// "PlayStation 5 (Disc)" → "PlayStation 5", "PS5 Digital Edition" → "PS5": peripherals fit every variant of a
    /// device, so variant words would only narrow the search for comparable offers.
    /// </summary>
    internal static string PeripheralBaseName(string name)
    {
        var withoutEdition = RemoveEdition(ParenthesesRegex().Replace(name, " "));
        var words = withoutEdition.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !VariantEditionWords.Contains(TextNormalizer.Normalize(word)));
        return string.Join(' ', words);
    }

    [GeneratedRegex(@"\([^)]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex ParenthesesRegex();

    /// <summary>"Xbox Series X Halo Edition" → "Xbox Series X": editions rarely have their own comparables.</summary>
    public static string RemoveEdition(string text) => EditionRegex().Replace(text, string.Empty).Trim();

    private static int? ParseQuantity(string word)
    {
        var match = QuantityRegex().Match(word);
        if (match.Success && int.TryParse(match.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
        {
            return count is >= 1 and <= 20 ? count : null;
        }

        return NumberWords.TryGetValue(TextNormalizer.Normalize(word), out var number) ? number : null;
    }

    /// <summary>
    /// Commas are not separators: they mostly list specs ("i7, 16GB RAM, RTX 3060"). A plus attached to a word belongs
    /// to the model ("Galaxy S24+ 256GB"), unless another word is attached to it ("PS5+Controller") or a peripheral or
    /// games follow ("PS5+ 2 Controller").
    /// </summary>
    [GeneratedRegex(@"\s*((?<![\p{L}\d])\+|\+(?=[\p{L}\d])(?!\d+\s*(?:GB|TB))|\+(?=\s+(?:\d{1,2}\s*x?\s*)?(?:Controller|Gamepads?|Joy-?Cons?|Lenkrad|Headset|Kamera|Ladestation|Dock|Tastatur|Maus|Spiele?|Games?)(?![\p{L}]))|&|\s(?:und|mit|inkl\.?|inklusive|incl\.?|plus|sowie|samt)\s)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeparatorRegex();

    [GeneratedRegex(@"(?<![\w.])\d{1,2}\s*x?\s*(?:Controller|Gamepads?|Joy-?Cons?|Spiele|Games)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingPeripheralRegex();

    [GeneratedRegex(@"\b(?<name>[\p{L}\d][\p{L}\d-]*)\s+Edition\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EditionRegex();

    [GeneratedRegex(@"^(?:x?(?<n>\d{1,2})x?|(?<n>\d{1,2})\s*stk\.?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuantityRegex();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}\-./]*\+?", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();
}
