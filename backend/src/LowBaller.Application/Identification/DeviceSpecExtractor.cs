using System.Globalization;
using System.Text.RegularExpressions;
using LowBaller.Domain.Products;

namespace LowBaller.Application.Identification;

/// <summary>Brand, model line and configuration of a computer found in a text.</summary>
public sealed record DeviceDescription(string? Brand, string? ModelLine, DeviceSpecs Specs, bool MentionsLaptop);

/// <summary>
/// Reads brand, model line and configuration (CPU, GPU, RAM, SSD, display) of laptops and PCs from listing text,
/// e.g. "MSI Katana GF66 i5-12450H RTX 3050 16GB RAM 512GB SSD 15,6 Zoll 144Hz". Also used on comparable offers,
/// so target and comparables are described the same way.
/// </summary>
public static partial class DeviceSpecExtractor
{
    private static readonly (string Brand, string[] Lines)[] Brands =
    [
        ("MSI", ["Katana", "Sword", "Cyborg", "Thin GF63", "GF63", "GF65", "GF75", "GL66", "GP66", "GE66", "GS66", "Bravo", "Pulse", "Crosshair", "Stealth", "Raider", "Vector", "Titan", "Alpha", "Delta", "Modern", "Prestige", "Thin"]),
        ("Lenovo", ["Legion Pro 7", "Legion Pro 5", "Legion Slim 5", "Legion Slim 7", "Legion 7", "Legion 5", "Legion", "LOQ", "IdeaPad Gaming 3", "IdeaPad", "ThinkPad", "ThinkBook", "Yoga"]),
        ("ASUS", ["ROG Strix Scar", "ROG Strix", "ROG Zephyrus", "ROG Flow", "ROG", "TUF Gaming", "TUF", "Vivobook", "Zenbook"]),
        ("Acer", ["Nitro 5", "Nitro V", "Nitro", "Predator Helios", "Predator Triton", "Predator", "Aspire", "Swift"]),
        ("HP", ["Victus", "Omen", "Pavilion Gaming", "Pavilion", "EliteBook", "ProBook", "Envy", "Spectre"]),
        ("Dell", ["Alienware", "G15", "G16", "G5", "G3", "XPS", "Inspiron", "Latitude", "Vostro"]),
        ("Alienware", ["m15", "m16", "m17", "m18", "x15", "x17"]),
        ("Apple", ["MacBook Pro", "MacBook Air", "MacBook", "Mac mini", "iMac"]),
        ("Razer", ["Blade 14", "Blade 15", "Blade 16", "Blade 17", "Blade 18", "Blade"]),
        ("Gigabyte", ["Aorus", "Aero", "G5", "G6"]),
        ("Medion", ["Erazer", "Akoya"]),
        ("Samsung", ["Galaxy Book"]),
        ("Microsoft", ["Surface Laptop", "Surface Pro", "Surface Book"]),
        ("Huawei", ["MateBook"]),
        ("Xiaomi", ["RedmiBook", "Mi Notebook"]),
        ("Schenker", []),
        ("XMG", []),
        ("Tuxedo", []),
        ("Toshiba", ["Satellite", "Dynabook"]),
        ("Fujitsu", ["Lifebook"]),
    ];

    /// <summary>Laptop GPU performance index (rough, relative; RTX 3050 = 45).</summary>
    private static readonly Dictionary<string, double> GpuScores = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MX 150"] = 9, ["MX 250"] = 10, ["MX 350"] = 11, ["MX 450"] = 14, ["MX 550"] = 16, ["MX 570"] = 18,
        ["GTX 1050"] = 20, ["GTX 1050 Ti"] = 24, ["GTX 1060"] = 33, ["GTX 1070"] = 42, ["GTX 1080"] = 50,
        ["GTX 1650"] = 30, ["GTX 1650 Ti"] = 32, ["GTX 1660 Ti"] = 42,
        ["RTX 2050"] = 32, ["RTX 2060"] = 52, ["RTX 2070"] = 62, ["RTX 2070 Super"] = 66, ["RTX 2080"] = 72, ["RTX 2080 Super"] = 76,
        ["RTX 3050"] = 45, ["RTX 3050 Ti"] = 50, ["RTX 3060"] = 68, ["RTX 3070"] = 82, ["RTX 3070 Ti"] = 88, ["RTX 3080"] = 95, ["RTX 3080 Ti"] = 105,
        ["RTX 4050"] = 66, ["RTX 4060"] = 78, ["RTX 4070"] = 88, ["RTX 4080"] = 118, ["RTX 4090"] = 138,
        ["RTX 5050"] = 74, ["RTX 5060"] = 92, ["RTX 5070"] = 105, ["RTX 5070 Ti"] = 122, ["RTX 5080"] = 140, ["RTX 5090"] = 160,
        ["RX 5500M"] = 35, ["RX 5600M"] = 50, ["RX 6500M"] = 38, ["RX 6600M"] = 68, ["RX 6650M"] = 72, ["RX 6700M"] = 80,
        ["RX 6800M"] = 92, ["RX 6850M XT"] = 98, ["RX 7600S"] = 70, ["RX 7600M"] = 74, ["RX 7600M XT"] = 80, ["RX 7700S"] = 82,
    };

    public static DeviceDescription Describe(string? text)
    {
        var source = text ?? string.Empty;
        var (brand, modelLine) = FindBrandAndLine(source);
        var gpu = FindGpu(source);
        var cpu = FindCpu(source, brand == "Apple" || AppleRegex().IsMatch(source));
        var specs = new DeviceSpecs
        {
            Cpu = cpu?.Name,
            CpuScore = cpu?.Score,
            Gpu = gpu?.Name,
            GpuScore = gpu?.Score,
            RamGb = FindRam(source),
            StorageGb = FindStorage(source),
            DisplayInches = FindDisplay(source),
            RefreshRateHz = RefreshRegex().Match(source) is { Success: true } hz && int.TryParse(hz.Groups["hz"].Value, CultureInfo.InvariantCulture, out var rate) && rate is >= 60 and <= 500 ? rate : null,
        };
        return new DeviceDescription(brand, modelLine, specs, LaptopRegex().IsMatch(source));
    }

    /// <summary>Merges two descriptions field by field; <paramref name="primary"/> wins.</summary>
    public static DeviceSpecs Merge(DeviceSpecs primary, DeviceSpecs secondary) => new()
    {
        Cpu = primary.Cpu ?? secondary.Cpu,
        CpuScore = primary.Cpu is not null ? primary.CpuScore : secondary.CpuScore,
        Gpu = primary.Gpu ?? secondary.Gpu,
        GpuScore = primary.Gpu is not null ? primary.GpuScore : secondary.GpuScore,
        RamGb = primary.RamGb ?? secondary.RamGb,
        StorageGb = primary.StorageGb ?? secondary.StorageGb,
        DisplayInches = primary.DisplayInches ?? secondary.DisplayInches,
        RefreshRateHz = primary.RefreshRateHz ?? secondary.RefreshRateHz,
    };

    /// <summary>
    /// Search phrase that finds devices with similar components across brands: "Laptop RTX 3050 i5".
    /// </summary>
    public static string SpecSearchQuery(DeviceSpecs specs, bool laptop)
    {
        var parts = new List<string> { laptop ? "Laptop" : "PC" };
        if (specs.Gpu is not null)
        {
            parts.Add(specs.Gpu.Replace("NVIDIA ", string.Empty, StringComparison.Ordinal).Replace("AMD ", string.Empty, StringComparison.Ordinal));
        }

        if (specs.Cpu is not null && ShortCpu(specs.Cpu) is { } shortCpu)
        {
            parts.Add(shortCpu);
        }

        if (specs.Gpu is null && specs.RamGb is { } ram)
        {
            parts.Add($"{ram}GB");
        }

        return string.Join(' ', parts);
    }

    /// <summary>"Intel Core i5-12450H" → "i5", "AMD Ryzen 7 5800H" → "Ryzen 7", "Apple M2 Pro" → "M2 Pro".</summary>
    public static string? ShortCpu(string cpu)
    {
        if (IntelShortRegex().Match(cpu) is { Success: true } intel)
        {
            return intel.Value.ToLowerInvariant().Replace("core ", string.Empty, StringComparison.Ordinal);
        }

        if (RyzenShortRegex().Match(cpu) is { Success: true } ryzen)
        {
            return ryzen.Value;
        }

        return cpu.StartsWith("Apple ", StringComparison.Ordinal) ? cpu["Apple ".Length..] : null;
    }

    /// <summary>True when the text names a GPU, CPU or RAM, i.e. it is a spec list rather than a model name.</summary>
    public static bool LooksLikeSpecList(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var description = Describe(text);
        return description.Specs.HasProcessorOrGraphics || description.Specs.RamGb is not null;
    }

    private static (string? Brand, string? Line) FindBrandAndLine(string text)
    {
        foreach (var (brand, lines) in Brands)
        {
            foreach (var line in lines)
            {
                var match = Regex.Match(text, $@"(?<![\p{{L}}\d]){Regex.Escape(line).Replace(@"\ ", @"\s*", StringComparison.Ordinal)}(?![\p{{L}}])(?<code>(?>\s+[A-Za-z]{{0,3}}\d[\w-]{{0,6}})(?![.,]\d)(?!\s*(?:Zoll|Hz|GB|TB|""|-Zoll)))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!match.Success)
                {
                    continue;
                }

                var code = match.Groups["code"].Value.Trim();
                var codeIsSpec = code.Length == 0 || SpecTokenRegex().IsMatch(code);
                var name = Canonical(line) + (codeIsSpec ? string.Empty : " " + code.ToUpperInvariant());
                return (brand == "Alienware" || line == "Alienware" ? "Dell" : brand, line == "Alienware" ? "Alienware" : name);
            }
        }

        foreach (var (brand, _) in Brands)
        {
            if (Regex.IsMatch(text, $@"(?<![\p{{L}}\d]){Regex.Escape(brand)}(?![\p{{L}}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return (brand == "Alienware" ? "Dell" : brand, brand == "Alienware" ? "Alienware" : null);
            }
        }

        return (null, null);

        static string Canonical(string line) => line;
    }

    private static (string Name, double? Score)? FindGpu(string text)
    {
        if (NvidiaRegex().Match(text) is { Success: true } nvidia)
        {
            var series = nvidia.Groups["series"].Value.ToUpperInvariant();
            var suffix = nvidia.Groups["suffix"].Value switch
            {
                { Length: 0 } => string.Empty,
                var s when s.Equals("ti", StringComparison.OrdinalIgnoreCase) => " Ti",
                _ => " Super",
            };
            var key = $"{series} {nvidia.Groups["number"].Value}{suffix}";
            return ($"NVIDIA {key}", GpuScores.TryGetValue(key, out var score) ? score : null);
        }

        if (RadeonRegex().Match(text) is { Success: true } radeon)
        {
            var key = $"RX {radeon.Groups["number"].Value}{radeon.Groups["suffix"].Value.ToUpperInvariant()}".Trim();
            var score = GpuScores.TryGetValue(key, out var s) ? s : GpuScores.TryGetValue(key + "M", out var m) ? m : (double?)null;
            return ($"AMD Radeon {key}", score);
        }

        return null;
    }

    private static (string Name, double? Score)? FindCpu(string text, bool apple)
    {
        if (IntelModelRegex().Match(text) is { Success: true } intelModel)
        {
            var tier = int.Parse(intelModel.Groups["tier"].Value, CultureInfo.InvariantCulture);
            var number = intelModel.Groups["number"].Value;
            var suffix = intelModel.Groups["suffix"].Value.ToUpperInvariant();
            // 5 digits (12450H) or 4 digits with G graphics (1135G7) carry a two-digit generation.
            var twoDigitGeneration = number.Length == 5 || (number.StartsWith('1') && suffix.StartsWith('G'));
            var generation = int.Parse(twoDigitGeneration ? number[..2] : number[..1], CultureInfo.InvariantCulture);
            return ($"Intel Core i{tier}-{number}{suffix}", IntelScore(tier, generation, suffix));
        }

        if (IntelGenerationRegex().Match(text) is { Success: true } intelGen)
        {
            var tier = int.Parse(intelGen.Groups["tier"].Value, CultureInfo.InvariantCulture);
            var generation = int.Parse(intelGen.Groups["gen"].Value, CultureInfo.InvariantCulture);
            return ($"Intel Core i{tier} ({generation}. Gen)", IntelScore(tier, generation, string.Empty));
        }

        if (CoreUltraRegex().Match(text) is { Success: true } ultra)
        {
            var tier = int.Parse(ultra.Groups["tier"].Value, CultureInfo.InvariantCulture);
            return ($"Intel Core Ultra {tier} {ultra.Groups["number"].Value.ToUpperInvariant()}".Trim(), tier switch { 5 => 58, 7 => 70, _ => 82 });
        }

        if (RyzenRegex().Match(text) is { Success: true } ryzen)
        {
            var tier = int.Parse(ryzen.Groups["tier"].Value, CultureInfo.InvariantCulture);
            var number = ryzen.Groups["number"].Value.ToUpperInvariant();
            double score = TierBase(tier);
            if (number.Length >= 4 && char.IsDigit(number[0]))
            {
                score += (number[0] - '4') * 4;
            }

            return ($"AMD Ryzen {tier}{(number.Length > 0 ? " " + number : string.Empty)}", score);
        }

        if (apple && AppleChipRegex().Match(text) is { Success: true } chip)
        {
            var generation = int.Parse(chip.Groups["gen"].Value, CultureInfo.InvariantCulture);
            var variant = chip.Groups["variant"].Value;
            var score = 52 + (generation * 8) + (variant.Equals("Pro", StringComparison.OrdinalIgnoreCase) ? 15 : variant.Length > 0 ? 25 : 0);
            return ($"Apple M{generation}{(variant.Length > 0 ? " " + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(variant.ToLowerInvariant()) : string.Empty)}", score);
        }

        if (IntelTierRegex().Match(text) is { Success: true } intelTier)
        {
            var tier = int.Parse(intelTier.Groups["tier"].Value, CultureInfo.InvariantCulture);
            return ($"Intel Core i{tier}", TierBase(tier));
        }

        return null;
    }

    private static double TierBase(int tier) => tier switch { 3 => 30, 5 => 42, 7 => 55, _ => 68 };

    private static double IntelScore(int tier, int generation, string suffix) =>
        TierBase(tier) + (Math.Clamp(generation, 6, 15) - 10) * 4 + (suffix.Contains("HX", StringComparison.Ordinal) ? 8 : suffix.StartsWith('U') ? -8 : 0);

    private static int? FindRam(string text)
    {
        foreach (Match match in RamRegex().Matches(text))
        {
            var value = match.Groups["a"].Success ? match.Groups["a"].Value : match.Groups["b"].Value;
            if (int.TryParse(value, CultureInfo.InvariantCulture, out var gb) && IsRamSize(gb))
            {
                return gb;
            }
        }

        // "16 GB / 512 GB": a small amount without "RAM" next to a storage amount is the memory.
        foreach (Match match in BareGigabyteRegex().Matches(text))
        {
            if (int.TryParse(match.Groups["gb"].Value, CultureInfo.InvariantCulture, out var gb) && gb <= 64 && IsRamSize(gb)
                && match.Groups["unit"].Value.Equals("GB", StringComparison.OrdinalIgnoreCase))
            {
                return gb;
            }
        }

        return null;

        static bool IsRamSize(int gb) => (gb is >= 2 and <= 256 && (gb & (gb - 1)) == 0) || gb is 12 or 24 or 48 or 96;
    }

    private static int? FindStorage(string text)
    {
        foreach (Match match in StorageRegex().Matches(text))
        {
            var value = match.Groups["a"].Success ? match.Groups["a"] : match.Groups["b"];
            var unit = match.Groups["ua"].Success ? match.Groups["ua"].Value : match.Groups["ub"].Value;
            if (int.TryParse(value.Value, CultureInfo.InvariantCulture, out var amount))
            {
                var gb = unit.Equals("TB", StringComparison.OrdinalIgnoreCase) ? amount * 1024 : amount;
                if (gb is >= 64 and <= 16384)
                {
                    return gb;
                }
            }
        }

        // "500 GB" or "1TB" without a storage word: amounts from 120 GB up are storage, not memory.
        foreach (Match match in BareGigabyteRegex().Matches(text))
        {
            if (int.TryParse(match.Groups["gb"].Value, CultureInfo.InvariantCulture, out var amount))
            {
                var gb = match.Groups["unit"].Value.Equals("TB", StringComparison.OrdinalIgnoreCase) ? amount * 1024 : amount;
                if (gb is >= 120 and <= 16384)
                {
                    return gb;
                }
            }
        }

        return null;
    }

    private static double? FindDisplay(string text)
    {
        var match = DisplayRegex().Match(text);
        return match.Success && double.TryParse(match.Groups["size"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var inches)
            && inches is >= 10 and <= 21
                ? inches
                : null;
    }

    [GeneratedRegex(@"(?<![\p{L}])(?:nvidia\s*)?(?:geforce\s*)?(?<series>RTX|GTX|MX)\s*-?\s*(?<number>\d{3,4})(?:\s*(?<suffix>Ti|Super))?(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NvidiaRegex();

    [GeneratedRegex(@"(?<![\p{L}])(?:amd\s*)?(?:radeon\s*)?RX\s*-?\s*(?<number>\d{4})\s*(?<suffix>M\s*XT|M|S|XT)?(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RadeonRegex();

    [GeneratedRegex(@"(?<![\p{L}\d])(?:intel\s*)?(?:core\s*)?i(?<tier>[3579])\s*[-\s]?\s*(?<number>\d{4,5})(?<suffix>(?:[A-Z]{1,2}\d?)?)(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelModelRegex();

    [GeneratedRegex(@"(?<![\p{L}\d])(?:intel\s*)?(?:core\s*)?i(?<tier>[3579])\s*[-\s,]*\s*(?<gen>\d{1,2})\s*\.?\s*(?:gen\w*|generation)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelGenerationRegex();

    [GeneratedRegex(@"(?<![\p{L}\d])(?:intel\s*)?(?:core\s*)?i(?<tier>[3579])(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelTierRegex();

    [GeneratedRegex(@"core\s*ultra\s*(?<tier>[579])(?:\s*(?<number>\d{3}[A-Z]{0,2}))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CoreUltraRegex();

    [GeneratedRegex(@"ryzen\s*(?<tier>[3579])(?:\s*(?<number>\d{4}[A-Z]{0,2}))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RyzenRegex();

    [GeneratedRegex(@"(?<![\p{L}\d])M(?<gen>[1-5])(?:\s*(?<variant>Pro|Max|Ultra))?(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppleChipRegex();

    [GeneratedRegex(@"apple|macbook|imac|mac mini", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppleRegex();

    [GeneratedRegex(@"(?:(?<a>\d{1,3})\s*GB\s*(?:DDR\d\s*)?(?:RAM|Arbeitsspeicher|DDR\d))|(?:(?:RAM|Arbeitsspeicher)\s*[:\-]?\s*(?<b>\d{1,3})\s*GB)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RamRegex();

    [GeneratedRegex(@"(?:(?<a>\d{1,4})\s*(?<ua>GB|TB)\s*(?:NVMe\s*|M\.2\s*|PCIe\s*)*(?:SSD|HDD|NVMe|Festplatte|Speicher))|(?:(?:SSD|Festplatte|Speicher)\s*[:\-]?\s*(?<b>\d{1,4})\s*(?<ub>GB|TB))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StorageRegex();

    [GeneratedRegex(@"(?<![\d.,])(?<gb>\d{1,4})\s*(?<unit>GB|TB)(?!\s*(?:DDR|RAM|Arbeitsspeicher|VRAM|GDDR))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareGigabyteRegex();

    [GeneratedRegex(@"(?<size>\d{2}(?:[.,]\d)?)\s*(?:Zoll|""|''|”|inch|-Zoll)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DisplayRegex();

    [GeneratedRegex(@"(?<hz>\d{2,3})\s*Hz", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RefreshRegex();

    [GeneratedRegex(@"laptop|notebook|macbook|ultrabook|gaming-?laptop", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaptopRegex();

    [GeneratedRegex(@"^(?:RTX|GTX|MX|RX|i[3579]|\d+\s*(?:GB|TB|Hz|Zoll)|DDR\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpecTokenRegex();

    [GeneratedRegex(@"i[3579]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelShortRegex();

    [GeneratedRegex(@"Ryzen [3579]", RegexOptions.CultureInvariant)]
    private static partial Regex RyzenShortRegex();
}
