using System.Globalization;
using System.Text.RegularExpressions;
using LowBaller.Application.Valuation;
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

    /// <summary>
    /// Reads a text. Component scores come from <paramref name="index"/> (default: the shared Blender Open Data index);
    /// <paramref name="laptop"/> tells laptop from desktop graphics where the text itself does not.
    /// </summary>
    public static DeviceDescription Describe(string? text, bool? laptop = null, ComponentPerformanceIndex? index = null)
    {
        var source = text ?? string.Empty;
        var (brand, modelLine) = FindBrandAndLine(source);
        var mentionsLaptop = LaptopRegex().IsMatch(source);
        var specs = new DeviceSpecs
        {
            Cpu = FindCpu(source, brand == "Apple" || AppleRegex().IsMatch(source)),
            Gpu = FindGpu(source),
            RamGb = FindRam(source),
            StorageGb = FindStorage(source),
            DisplayInches = FindDisplay(source),
            RefreshRateHz = RefreshRegex().Match(source) is { Success: true } hz && int.TryParse(hz.Groups["hz"].Value, CultureInfo.InvariantCulture, out var rate) && rate is >= 60 and <= 500 ? rate : null,
        };
        var isLaptop = laptop ?? (mentionsLaptop || specs.DisplayInches is not null || (specs.Gpu?.EndsWith('M') ?? false));
        return new DeviceDescription(brand, modelLine, WithScores(specs, isLaptop, index), mentionsLaptop);
    }

    /// <summary>True for a laptop, false for a desktop PC, null when the text does not tell.</summary>
    public static bool? DetectLaptop(string? text)
    {
        var source = text ?? string.Empty;
        if (LaptopRegex().IsMatch(source) || FindDisplay(source) is not null || (FindGpu(source)?.EndsWith('M') ?? false))
        {
            return true;
        }

        return DesktopRegex().IsMatch(source) ? false : null;
    }

    /// <summary>Looks up the performance index of processor and graphics chip.</summary>
    public static DeviceSpecs WithScores(DeviceSpecs specs, bool laptop, ComponentPerformanceIndex? index = null)
    {
        ArgumentNullException.ThrowIfNull(specs);
        var table = index ?? ComponentPerformanceIndex.Shared;
        var cpu = specs.Cpu is null ? null : table.Processor(specs.Cpu);
        var gpu = specs.Gpu is null ? null : table.Graphics(specs.Gpu, laptop);
        return specs with
        {
            CpuScore = cpu?.Index,
            CpuScoreSource = cpu?.Source,
            GpuScore = gpu?.Index,
            GpuScoreSource = gpu?.Source,
        };
    }

    /// <summary>
    /// Merges two descriptions field by field. The more exact component wins: "Intel Core i7-2670QM" deep down in the
    /// description beats "Intel Core i7" in the title; otherwise <paramref name="primary"/> wins.
    /// </summary>
    public static DeviceSpecs Merge(DeviceSpecs primary, DeviceSpecs secondary)
    {
        var cpuFromSecondary = Exactness(secondary.Cpu) > Exactness(primary.Cpu);
        var gpuFromSecondary = Exactness(secondary.Gpu) > Exactness(primary.Gpu);
        return new()
        {
            Cpu = cpuFromSecondary ? secondary.Cpu : primary.Cpu,
            CpuScore = cpuFromSecondary ? secondary.CpuScore : primary.CpuScore,
            CpuScoreSource = cpuFromSecondary ? secondary.CpuScoreSource : primary.CpuScoreSource,
            Gpu = gpuFromSecondary ? secondary.Gpu : primary.Gpu,
            GpuScore = gpuFromSecondary ? secondary.GpuScore : primary.GpuScore,
            GpuScoreSource = gpuFromSecondary ? secondary.GpuScoreSource : primary.GpuScoreSource,
            RamGb = primary.RamGb ?? secondary.RamGb,
            StorageGb = primary.StorageGb ?? secondary.StorageGb,
            DisplayInches = primary.DisplayInches ?? secondary.DisplayInches,
            RefreshRateHz = primary.RefreshRateHz ?? secondary.RefreshRateHz,
        };
    }

    /// <summary>0 = none, 1 = family only ("Intel Core i7", "AMD Ryzen 7"), 2 = generation, 3 = exact model number.</summary>
    public static int Exactness(string? component) => component switch
    {
        null => 0,
        _ when ExactModelRegex().IsMatch(component) => 3,
        _ when component.Contains("Gen)", StringComparison.Ordinal) => 2,
        _ => 1,
    };

    /// <summary>
    /// False only when two processor names contradict each other: other family, generation or model number.
    /// "Intel Core i5" may be an i5-12450H, but an i5-12500H is not.
    /// </summary>
    public static bool MayBeSameProcessor(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (ComponentPerformanceIndex.Key(a) == ComponentPerformanceIndex.Key(b))
        {
            return true;
        }

        if ((Exactness(a) == 3 && Exactness(b) == 3) || ShortCpu(a) is not { } family
            || !string.Equals(family, ShortCpu(b), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IntelGeneration(a) is not { } generationA || IntelGeneration(b) is not { } generationB || generationA == generationB;
    }

    /// <summary>"Intel Core i5-12450H" and "Intel Core i5 (12. Gen)" → 12, "i5-8250U" → 8, "i5-1135G7" → 11.</summary>
    private static int? IntelGeneration(string cpu)
    {
        var match = IntelGenerationOfNameRegex().Match(cpu);
        if (!match.Success)
        {
            return null;
        }

        if (match.Groups["gen"].Success)
        {
            return int.Parse(match.Groups["gen"].Value, CultureInfo.InvariantCulture);
        }

        var number = match.Groups["number"].Value;
        return int.Parse(number.Length == 5 || number[0] == '1' ? number[..2] : number[..1], CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// True when a title names a graphics card or processor but nothing that points to a complete computer:
    /// "MSI GeForce RTX 3050 Ventus 8GB", "RTX 3050 Laptop GPU", "Intel Core i5-12400F". A card's "8GB" is no evidence.
    /// </summary>
    public static bool LooksLikeStandaloneComponent(string title, DeviceDescription description)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(description);
        var specs = description.Specs;
        if (!specs.HasProcessorOrGraphics || (specs.Cpu is not null && (specs.Gpu is not null || specs.RamGb is not null || specs.StorageGb is not null)))
        {
            return false;
        }

        return specs.DisplayInches is null && !NamesComputer(title, description);
    }

    /// <summary>
    /// The text names a computer by model line or by a word like "Laptop". "ROG Strix" and "TUF Gaming" are graphics
    /// cards, too; "ROG Strix G15" and "TUF Gaming F15" are laptops.
    /// </summary>
    private static bool NamesComputer(string text, DeviceDescription description) =>
        (description.ModelLine is { } line && !GraphicsCardLines.Contains(line))
        || ComputerRegex().IsMatch(ComponentWordRegex().Replace(text, " "));

    private static readonly HashSet<string> GraphicsCardLines = new(StringComparer.OrdinalIgnoreCase) { "ROG Strix", "ROG", "TUF Gaming", "TUF", "Aorus", "Aero", "Pulse" };

    /// <summary>
    /// Search phrase that finds devices with similar components across brands: "Laptop RTX 3050 i5".
    /// </summary>
    public static string SpecSearchQuery(DeviceSpecs specs, bool laptop)
    {
        var parts = new List<string> { laptop ? "Laptop" : "PC" };
        if (specs.Gpu is not null)
        {
            parts.Add(specs.Gpu.Replace("NVIDIA GeForce ", string.Empty, StringComparison.Ordinal).Replace("AMD Radeon ", string.Empty, StringComparison.Ordinal));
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

    /// <summary>
    /// True for a part of a computer's configuration ("RTX 3050", "i5-12450H 16GB RAM", "Gigabyte RTX 3050"), false for
    /// a device of its own that names its configuration ("Lenovo ThinkPad i5-8250U", "iPhone 8 64GB").
    /// </summary>
    public static bool IsSpecFragment(string? text)
    {
        if (!LooksLikeSpecList(text))
        {
            return false;
        }

        var description = Describe(text);
        if (description.Specs.HasProcessorOrGraphics)
        {
            var namesComputer = NamesComputer(text!, description)
                || (description.Brand is not (null or "Apple") && description.Specs.Cpu is not null);
            return !namesComputer;
        }

        // Only an amount of memory: "16GB RAM" is a configuration, "iPhone 8 64GB" is not.
        return RamRegex().IsMatch(text!)
            || !TextNormalizer.Tokenize(BareGigabyteRegex().Replace(text!, " ")).Any(word => word.Any(char.IsLetter) && !MemoryWords.Contains(word));
    }

    /// <summary>True when a text names a computer or at least a processor or graphics chip.</summary>
    public static bool DescribesComputer(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var description = Describe(text);
        return description.Specs.HasProcessorOrGraphics || NamesComputer(text, description);
    }

    private static readonly HashSet<string> MemoryWords = ["gb", "tb", "ssd", "hdd", "nvme", "speicher", "festplatte", "ddr"];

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

    private static string? FindGpu(string text)
    {
        if (NvidiaRegex().Match(text) is { Success: true } nvidia)
        {
            var series = nvidia.Groups["series"].Value.ToUpperInvariant();
            var mobile = nvidia.Groups["mobile"].Success ? "M" : string.Empty;
            var suffix = nvidia.Groups["suffix"].Value switch
            {
                { Length: 0 } => string.Empty,
                var s when s.Equals("ti", StringComparison.OrdinalIgnoreCase) => " Ti",
                _ => " Super",
            };
            return $"NVIDIA GeForce {series} {nvidia.Groups["number"].Value}{mobile}{suffix}";
        }

        if (RadeonRegex().Match(text) is { Success: true } radeon)
        {
            var suffix = string.Concat(radeon.Groups["suffix"].Value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
            return $"AMD Radeon RX {radeon.Groups["number"].Value}{(suffix.EndsWith("XT", StringComparison.Ordinal) && suffix.Length > 2 ? suffix[..^2] + " XT" : suffix)}".Trim();
        }

        return null;
    }

    private static string? FindCpu(string text, bool apple)
    {
        if (IntelModelRegex().Match(text) is { Success: true } intelModel)
        {
            return $"Intel Core i{intelModel.Groups["tier"].Value}-{intelModel.Groups["number"].Value}{intelModel.Groups["suffix"].Value.ToUpperInvariant()}";
        }

        if (CoreUltraRegex().Match(text) is { Success: true } ultra)
        {
            return $"Intel Core Ultra {ultra.Groups["tier"].Value} {ultra.Groups["number"].Value.ToUpperInvariant()}".Trim();
        }

        if (RyzenRegex().Match(text) is { Success: true } ryzen)
        {
            var number = ryzen.Groups["number"].Value.ToUpperInvariant();
            return $"AMD Ryzen {ryzen.Groups["tier"].Value}{(number.Length > 0 ? " " + number : string.Empty)}";
        }

        if (apple && AppleChipRegex().Match(text) is { Success: true } chip)
        {
            var variant = chip.Groups["variant"].Value;
            return $"Apple M{chip.Groups["gen"].Value}{(variant.Length > 0 ? " " + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(variant.ToLowerInvariant()) : string.Empty)}";
        }

        if (IntelGenerationRegex().Match(text) is { Success: true } intelGen)
        {
            return $"Intel Core i{intelGen.Groups["tier"].Value} ({int.Parse(intelGen.Groups["gen"].Value, CultureInfo.InvariantCulture)}. Gen)";
        }

        return IntelTierRegex().Match(text) is { Success: true } intelTier ? $"Intel Core i{intelTier.Groups["tier"].Value}" : null;
    }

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
        if (!match.Success)
        {
            // "Display: 15.6 / LED" without a unit, as in spec lists.
            match = DisplayLabelRegex().Match(text);
        }

        return match.Success && double.TryParse(match.Groups["size"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var inches)
            && inches is >= 10 and <= 21
                ? inches
                : null;
    }

    [GeneratedRegex(@"(?<![\p{L}])(?:nvidia\s*)?(?:geforce\s*)?(?<series>RTX|GTX|GT|MX)\s*-?\s*(?<number>\d{3,4})(?<mobile>M(?![\p{L}]))?(?:\s*(?<suffix>Ti|Super))?(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NvidiaRegex();

    [GeneratedRegex(@"(?<![\p{L}])(?:amd\s*)?(?:radeon\s*)?RX\s*-?\s*(?<number>\d{4})\s*(?<suffix>M\s*XT|M|S|XTX|XT)?(?![\dX])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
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

    [GeneratedRegex(@"(?<size>\d{2}(?:[.,]\d)?)\s*(?:Zoll|""|''|”|“|″|inch|-Zoll)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DisplayRegex();

    [GeneratedRegex(@"(?:Display|Bildschirm|Bildschirmgröße|Diagonale)\s*:\s*(?<size>\d{2}(?:[.,]\d)?)(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DisplayLabelRegex();

    [GeneratedRegex(@"(?<hz>\d{2,3})\s*Hz", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RefreshRegex();

    [GeneratedRegex(@"laptop|notebook|macbook|ultrabook|gaming-?laptop", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaptopRegex();

    [GeneratedRegex(@"(?<![\p{L}\d])(?:[\p{L}]+-)?(?:pc|computer|rechner|desktop|tower|midi-?tower|workstation)(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DesktopRegex();

    [GeneratedRegex(@"^(?:RTX|GTX|MX|RX|i[3579]|\d+\s*(?:GB|TB|Hz|Zoll)|DDR\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpecTokenRegex();

    [GeneratedRegex(@"\d{3,5}|Ryzen \d \d{4}|Apple M\d", RegexOptions.CultureInvariant)]
    private static partial Regex ExactModelRegex();

    [GeneratedRegex(@"i[3579](?:-(?<number>\d{4,5})|\s*\((?<gen>\d{1,2})\. Gen\))", RegexOptions.CultureInvariant)]
    private static partial Regex IntelGenerationOfNameRegex();

    /// <summary>Words for a component made for a computer: "Laptop GPU", "Notebook-Grafikkarte", "PC Grafikkarte", "für PC".</summary>
    [GeneratedRegex(@"(?:laptop|notebook|pc|computer|desktop)[\s-]*(?:gpu|grafik\w*|graphics|video|cpu|prozessor)|(?:für|for)\s+(?:gaming[\s-]*)?(?:laptop|notebook|pc|computer|desktop)s?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComponentWordRegex();

    [GeneratedRegex(@"laptop|notebook|macbook|ultrabook|(?<![\p{L}\d])(?:[\p{L}]+-)?(?:pc|computer|rechner|desktop|tower|workstation|all-in-one)(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComputerRegex();

    [GeneratedRegex(@"i[3579]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntelShortRegex();

    [GeneratedRegex(@"Ryzen [3579]", RegexOptions.CultureInvariant)]
    private static partial Regex RyzenShortRegex();
}
