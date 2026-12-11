using System.Globalization;
using System.Text.RegularExpressions;
using LowBaller.Domain.Products;

namespace LowBaller.Application.Identification;

/// <summary>
/// Rule-based extraction of listing features (condition, defects, accessories, storage, ...).
/// All inputs are untrusted text and are only pattern-matched, never executed or interpreted.
/// </summary>
public static partial class ListingFeatureExtractor
{
    private static readonly (string Phrase, string Label)[] DefectPhrases =
    [
        ("displaybruch", "Displaybruch"),
        ("display gebrochen", "Display gebrochen"),
        ("display gesprungen", "Display gesprungen"),
        ("display kaputt", "Display defekt"),
        ("display defekt", "Display defekt"),
        ("display bleibt schwarz", "Display bleibt schwarz"),
        ("bleibt schwarz", "Display bleibt schwarz"),
        ("kein bild", "Kein Bild"),
        ("glasbruch", "Glasbruch"),
        ("backcover gebrochen", "Rückseite gebrochen"),
        ("rueckseite gebrochen", "Rückseite gebrochen"),
        ("riss", "Riss/Sprung"),
        ("risse", "Riss/Sprung"),
        ("gesprungen", "Riss/Sprung"),
        ("wasserschaden", "Wasserschaden"),
        ("startet nicht", "Startet nicht"),
        ("geht nicht an", "Startet nicht"),
        ("laesst sich nicht einschalten", "Startet nicht"),
        ("bootloop", "Bootloop"),
        ("icloud gesperrt", "iCloud-/Aktivierungssperre"),
        ("icloud sperre", "iCloud-/Aktivierungssperre"),
        ("aktivierungssperre", "iCloud-/Aktivierungssperre"),
        ("face id defekt", "Face ID defekt"),
        ("ladebuchse defekt", "Ladebuchse defekt"),
        ("akku defekt", "Akku defekt"),
        ("kamera defekt", "Kamera defekt"),
        ("lautsprecher defekt", "Lautsprecher defekt"),
        ("artefakte", "Bildartefakte"),
        ("pixelfehler", "Pixelfehler"),
        ("funktioniert nicht", "Funktionsstörung"),
        ("ohne funktion", "Funktionsstörung"),
        ("fuer bastler", "Für Bastler"),
        ("bastlerware", "Für Bastler"),
        ("ersatzteilspender", "Ersatzteilspender"),
        ("defekt", "Als defekt beschrieben"),
        ("defekte", "Als defekt beschrieben"),
        ("kaputt", "Als kaputt beschrieben"),
    ];

    private static readonly (string Phrase, string Label)[] AccessoryPhrases =
    [
        ("ladekabel", "Ladekabel"),
        ("netzteil", "Netzteil"),
        ("ladegeraet", "Ladegerät"),
        ("huelle", "Hülle"),
        ("case", "Hülle"),
        ("panzerglas", "Panzerglas"),
        ("schutzfolie", "Schutzfolie"),
        ("controller", "Controller"),
        ("pencil", "Stift"),
        ("stift", "Stift"),
        ("tastatur", "Tastatur"),
        ("ladestation", "Ladestation"),
        ("armband", "Armband"),
        ("kopfhoerer", "Kopfhörer"),
        ("spiele", "Spiele"),
    ];

    private static readonly string[] AccessoryOnlyWords =
    [
        "huelle", "huellen", "case", "cover", "backcover", "bumper", "panzerglas", "schutzglas", "schutzfolie", "folie",
        "displayschutz", "ladekabel", "kabel", "netzteil", "ladegeraet", "adapter", "halterung", "staender", "halter",
        "controller", "gamepad", "ersatzteil", "ersatzteile", "gehaeuse", "skin", "aufkleber", "tasche", "armband",
        "armbaender", "ohrpolster", "backplate", "dock", "dockingstation", "ladestation", "fernbedienung", "seitenbuerste",
        "seitenbuersten", "hauptbuerste", "filter", "staubbeutel", "wischtuch", "wischtuecher", "leerkarton", "kuehler",
    ];

    private static readonly HashSet<string> InclusionWords =
    [
        "mit", "inkl", "inklusive", "incl", "plus", "und", "sowie", "samt", "dazu", "zzgl", "including", "with",
    ];

    private static readonly string[] ServiceWords =
    [
        "reparatur", "reparaturservice", "reparieren", "displaytausch", "akkutausch", "ankauf", "service", "miete", "mieten",
        "vermietung", "leihen",
    ];

    private static readonly string[] WantedWords = ["suche", "gesucht", "kaufe", "wtb", "ankauf"];

    private static readonly (string Phrase, string Color)[] ColorPhrases =
    [
        ("titan blau", "Blue Titanium"), ("blue titanium", "Blue Titanium"), ("titanium blue", "Blue Titanium"),
        ("titan natur", "Natural Titanium"), ("natural titanium", "Natural Titanium"),
        ("titan schwarz", "Black Titanium"), ("black titanium", "Black Titanium"),
        ("titan weiss", "White Titanium"), ("white titanium", "White Titanium"),
        ("wuestensand", "Desert Titanium"), ("desert titanium", "Desert Titanium"),
        ("space grau", "Space Gray"), ("space gray", "Space Gray"), ("space grey", "Space Gray"), ("spacegrau", "Space Gray"),
        ("space schwarz", "Space Black"), ("space black", "Space Black"),
        ("dunkellila", "Deep Purple"), ("deep purple", "Deep Purple"),
        ("mitternacht", "Midnight"), ("midnight", "Midnight"),
        ("polarstern", "Starlight"), ("starlight", "Starlight"),
        ("graphit", "Graphite"), ("graphite", "Graphite"),
        ("schwarz", "Black"), ("black", "Black"),
        ("weiss", "White"), ("white", "White"),
        ("blau", "Blue"), ("blue", "Blue"),
        ("silber", "Silver"), ("silver", "Silver"),
        ("gold", "Gold"),
        ("rot", "Red"), ("red", "Red"),
        ("gruen", "Green"), ("green", "Green"),
        ("lila", "Purple"), ("violett", "Purple"), ("purple", "Purple"),
        ("pink", "Pink"), ("rosa", "Pink"),
        ("gelb", "Yellow"), ("yellow", "Yellow"),
        ("grau", "Gray"), ("gray", "Gray"), ("grey", "Gray"),
    ];

    private static readonly (string Phrase, ItemCondition Condition)[] ConditionPhrases =
    [
        ("originalverpackt", ItemCondition.New),
        ("versiegelt", ItemCondition.New),
        ("sealed", ItemCondition.New),
        ("ungeoeffnet", ItemCondition.New),
        ("neu und unbenutzt", ItemCondition.New),
        ("brandneu", ItemCondition.New),
        ("wie neu", ItemCondition.LikeNew),
        ("neuwertig", ItemCondition.LikeNew),
        ("neuwertigem", ItemCondition.LikeNew),
        ("neuzustand", ItemCondition.LikeNew),
        ("sehr gut", ItemCondition.VeryGood),
        ("sehr guter", ItemCondition.VeryGood),
        ("sehr gutem", ItemCondition.VeryGood),
        ("top zustand", ItemCondition.VeryGood),
        ("starke gebrauchsspuren", ItemCondition.Acceptable),
        ("deutliche gebrauchsspuren", ItemCondition.Acceptable),
        ("guter zustand", ItemCondition.Good),
        ("gutem zustand", ItemCondition.Good),
        ("gebrauchsspuren", ItemCondition.Good),
        ("kratzer", ItemCondition.Acceptable),
        ("macken", ItemCondition.Acceptable),
        ("dellen", ItemCondition.Acceptable),
    ];

    public static IReadOnlyList<string> DetectDefects(IReadOnlyList<string> tokens)
    {
        var found = new List<string>();
        var coveredPositions = new HashSet<int>();

        foreach (var (phrase, label) in DefectPhrases)
        {
            var parts = TokenPhrases.Split(phrase);
            foreach (var index in TokenPhrases.FindAll(tokens, parts))
            {
                if (TokenPhrases.IsNegated(tokens, index, parts.Length, 3))
                {
                    continue;
                }

                var positions = Enumerable.Range(index, parts.Length).ToArray();
                if (positions.Any(coveredPositions.Contains))
                {
                    continue;
                }

                foreach (var position in positions)
                {
                    coveredPositions.Add(position);
                }

                if (!found.Contains(label))
                {
                    found.Add(label);
                }
            }
        }

        // A specific label makes the generic ones redundant.
        if (found.Count > 1)
        {
            found.RemoveAll(label => label is "Als defekt beschrieben" or "Als kaputt beschrieben");
        }

        return found;
    }

    public static IReadOnlyList<string> DetectAccessories(IReadOnlyList<string> tokens)
    {
        var found = new List<string>();
        foreach (var (phrase, label) in AccessoryPhrases)
        {
            if (TokenPhrases.ContainsAffirmed(tokens, TokenPhrases.Split(phrase), 2) && !found.Contains(label))
            {
                found.Add(label);
            }
        }

        return found;
    }

    public static bool? DetectOriginalPackaging(IReadOnlyList<string> tokens)
    {
        string[][] phrases =
        [
            ["ovp"], ["originalverpackung"], ["originalkarton"], ["original", "verpackung"], ["original", "karton"],
            ["originalverpackt"], ["karton"],
        ];

        if (phrases.Any(p => TokenPhrases.ContainsNegated(tokens, p, 2)))
        {
            return false;
        }

        return phrases.Any(p => TokenPhrases.ContainsAffirmed(tokens, p, 2)) ? true : null;
    }

    public static bool DetectWarranty(IReadOnlyList<string> tokens)
    {
        string[][] phrases = [["garantie"], ["herstellergarantie"], ["applecare"], ["apple", "care"]];
        return phrases.Any(p => TokenPhrases.ContainsAffirmed(tokens, p, 3));
    }

    public static bool DetectInvoice(IReadOnlyList<string> tokens)
    {
        string[][] phrases = [["rechnung"], ["kaufbeleg"], ["kassenbon"], ["kaufquittung"]];
        return phrases.Any(p => TokenPhrases.ContainsAffirmed(tokens, p, 3));
    }

    public static ItemCondition MapConditionAttribute(string? value)
    {
        var normalized = TextNormalizer.Normalize(value);
        return normalized switch
        {
            "neu" => ItemCondition.New,
            "neu mit etikett" => ItemCondition.New,
            "neu ohne etikett" => ItemCondition.LikeNew,
            "wie neu" => ItemCondition.LikeNew,
            "sehr gut" => ItemCondition.VeryGood,
            "gut" => ItemCondition.Good,
            "in ordnung" => ItemCondition.Acceptable,
            "defekt" => ItemCondition.Defective,
            _ => ItemCondition.Unknown,
        };
    }

    public static ItemCondition DetectCondition(string? conditionAttribute, IReadOnlyList<string> tokens, bool hasDefects)
    {
        if (hasDefects)
        {
            return ItemCondition.Defective;
        }

        var fromAttribute = MapConditionAttribute(conditionAttribute);
        if (fromAttribute != ItemCondition.Unknown)
        {
            return fromAttribute;
        }

        foreach (var (phrase, condition) in ConditionPhrases)
        {
            if (TokenPhrases.ContainsAffirmed(tokens, TokenPhrases.Split(phrase), 2))
            {
                return condition;
            }
        }

        return ItemCondition.Unknown;
    }

    public static int? DetectBatteryHealth(string? rawText)
    {
        var text = TextNormalizer.Simplify(rawText);
        foreach (var regex in new[] { BatteryBeforeRegex(), BatteryAfterRegex() })
        {
            var match = regex.Match(text);
            if (match.Success && int.TryParse(match.Groups["value"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                && value is >= 50 and <= 100)
            {
                return value;
            }
        }

        return null;
    }

    public static string? DetectColor(IReadOnlyList<string> tokens)
    {
        foreach (var (phrase, color) in ColorPhrases)
        {
            if (TokenPhrases.FindAll(tokens, TokenPhrases.Split(phrase)).Any())
            {
                return color;
            }
        }

        return null;
    }

    /// <summary>All storage values found in the text, in GB. RAM values are ignored.</summary>
    public static IReadOnlyList<int> DetectStorageValues(IReadOnlyList<string> tokens)
    {
        var values = new List<int>();
        for (var i = 0; i < tokens.Count - 1; i++)
        {
            var unit = tokens[i + 1];
            if (unit is not ("gb" or "tb"))
            {
                continue;
            }

            if (!int.TryParse(tokens[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
            {
                continue;
            }

            var next = i + 2 < tokens.Count ? tokens[i + 2] : string.Empty;
            var previous = i > 0 ? tokens[i - 1] : string.Empty;
            // "8 GB RAM" or "RAM 8 GB" – but not "8 GB RAM 256 GB", where "RAM" belongs to the previous value.
            var ramBefore = previous is "ram" && (i < 2 || tokens[i - 2] is not ("gb" or "tb"));
            if (next is "ram" or "arbeitsspeicher" or "ddr" or "lpddr" || ramBefore)
            {
                continue;
            }

            values.Add(unit == "tb" ? amount * 1024 : amount);
        }

        return values;
    }

    public static bool IsWantedAd(IReadOnlyList<string> titleTokens) =>
        WantedWords.Any(word => titleTokens.Contains(word));

    public static bool IsServiceOffer(IReadOnlyList<string> titleTokens) =>
        ServiceWords.Any(word => titleTokens.Contains(word));

    /// <summary>
    /// True when the title contains an accessory word that is not introduced as an included extra
    /// ("mit Hülle", "+ Controller", "2 Controller").
    /// </summary>
    /// <param name="titleTokens">Normalised title tokens.</param>
    /// <param name="productMatchEnd">Exclusive token index where the matched product name ends, or 0 if unknown.</param>
    public static bool IsAccessoryOnly(IReadOnlyList<string> titleTokens, int productMatchEnd)
    {
        for (var i = 0; i < titleTokens.Count; i++)
        {
            if (!AccessoryOnlyWords.Contains(titleTokens[i]))
            {
                continue;
            }

            var included = false;
            for (var j = Math.Max(0, i - 4); j < i; j++)
            {
                if (InclusionWords.Contains(titleTokens[j]))
                {
                    included = true;
                    break;
                }
            }

            if (!included && i - 1 >= productMatchEnd && productMatchEnd > 0
                && int.TryParse(titleTokens[i - 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
                && count is >= 1 and <= 6)
            {
                // "PS5 2 Controller" – a count in front of the accessory signals a bundle.
                included = true;
            }

            if (!included)
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"(?:akku|batterie)[a-z]*\s*(?:liegt\s*)?(?:noch\s*)?(?:bei|von|:|=|-)?\s*(?:ca\.?\s*|etwa\s*)?(?<value>\d{2,3})\s*%", RegexOptions.CultureInvariant)]
    private static partial Regex BatteryBeforeRegex();

    [GeneratedRegex(@"(?<value>\d{2,3})\s*%\s*(?:akku|batterie)", RegexOptions.CultureInvariant)]
    private static partial Regex BatteryAfterRegex();
}
