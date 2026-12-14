using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LowBaller.Application.Valuation;

/// <summary>Performance index of one component and where it comes from.</summary>
/// <param name="Index">Relative index: Intel Core i5-12450H = 50 (processors), laptop RTX 3050 = 45 (graphics).</param>
/// <param name="Source">"Blender Open Data", "Blender Open Data, Mittel der i5-12xxxH" or "KI-Schätzung (…)".</param>
/// <param name="IsEstimate">True when no benchmark of this exact component exists.</param>
public sealed record ComponentScore(double Index, string Source, bool IsEstimate);

public enum ComponentKind
{
    Processor,
    Graphics,
}

/// <summary>Raw Blender Open Data medians: one list of (device name, median score, benchmark count) per Blender version.</summary>
public sealed record BlenderBenchmarkData(string Retrieved, IReadOnlyList<BlenderVersionData> Versions);

public sealed record BlenderVersionData(
    string Version,
    IReadOnlyList<(string Device, double Score, int Samples)> Processors,
    IReadOnlyList<(string Device, double Score, int Samples)> Graphics);

/// <summary>
/// Performance of processors and graphics chips from Blender Open Data (opendata.blender.org, CC0): the median render
/// score per device. Scores of older Blender versions are converted to the newest one over the devices both contain,
/// so old hardware missing from new versions is still found. Render throughput grows faster than what buyers pay for
/// it, so the index is compressed (score^0.55). Components without a benchmark get an estimate (see
/// <see cref="AddEstimate"/>), which is marked as such.
/// </summary>
public sealed partial class ComponentPerformanceIndex
{
    /// <summary>Compression of benchmark scores: twice the render score ≈ 1.46× the index.</summary>
    public const double Compression = 0.55;

    private const string ReferenceProcessor = "i512450h";
    private const double ReferenceProcessorIndex = 50;
    private const string ReferenceGraphics = "rtx3050";
    private const double ReferenceGraphicsIndex = 45;

    /// <summary>A desktop chip in a laptop context (or the reverse) is about this much slower (or faster).</summary>
    private const double LaptopGraphicsFactor = 0.85;

    private readonly ConcurrentDictionary<string, ComponentScore> _estimates = new(StringComparer.Ordinal);
    private volatile Tables _tables;

    public ComponentPerformanceIndex(BlenderBenchmarkData data) => _tables = Build(data);

    /// <summary>The instance shared by the whole application, loaded from the snapshot shipped with it.</summary>
    public static ComponentPerformanceIndex Shared { get; } = new(LoadSnapshot());

    /// <summary>Date of the benchmark data in use.</summary>
    public string DataRetrieved => _tables.Retrieved;

    public int DeviceCount => _tables.Processors.Count + _tables.DesktopGraphics.Count + _tables.LaptopGraphics.Count;

    /// <summary>Replaces the benchmark data, e.g. with a fresh download. Estimates are kept.</summary>
    public void Load(BlenderBenchmarkData data) => _tables = Build(data);

    /// <summary>Index of a processor name as <see cref="Identification.DeviceSpecExtractor"/> writes it.</summary>
    public ComponentScore? Processor(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var tables = _tables;
        var key = Key(name);
        if (tables.Processors.TryGetValue(key, out var score))
        {
            return new ComponentScore(ToIndex(score, tables.ProcessorReference, ReferenceProcessorIndex), "Blender Open Data", false);
        }

        // "Intel Core i5 (12. Gen)": median of all benchmarked processors of that tier and generation, H models first.
        if (IntelGenerationRegex().Match(name) is { Success: true } generation)
        {
            var prefix = $"i{generation.Groups["tier"].Value}{generation.Groups["gen"].Value}";
            var pattern = new Regex($"^{prefix}\\d{{3}}(?<suffix>[a-z]*\\d?)$", RegexOptions.CultureInvariant);
            var family = tables.Processors.Where(pair => pattern.IsMatch(pair.Key)).ToList();
            var mobile = family.Where(pair => pattern.Match(pair.Key).Groups["suffix"].Value.StartsWith('h')).ToList();
            var chosen = mobile.Count > 0 ? mobile : family;
            if (chosen.Count > 0)
            {
                var median = Median(chosen.Select(pair => pair.Value));
                return new ComponentScore(
                    ToIndex(median, tables.ProcessorReference, ReferenceProcessorIndex),
                    $"Blender Open Data, Mittel der i{generation.Groups["tier"].Value}-{generation.Groups["gen"].Value}xxx{(mobile.Count > 0 ? "H" : string.Empty)}",
                    true);
            }
        }

        return _estimates.GetValueOrDefault(EstimateKey(ComponentKind.Processor, name, laptop: false));
    }

    /// <summary>Index of a graphics chip; laptop chips are slower than desktop chips of the same name.</summary>
    public ComponentScore? Graphics(string name, bool laptop)
    {
        ArgumentNullException.ThrowIfNull(name);
        var tables = _tables;
        var key = Key(name);
        var (primary, secondary, factor) = laptop
            ? (tables.LaptopGraphics, tables.DesktopGraphics, LaptopGraphicsFactor)
            : (tables.DesktopGraphics, tables.LaptopGraphics, 1 / LaptopGraphicsFactor);
        double? score = primary.TryGetValue(key, out var exact) ? exact
            : secondary.TryGetValue(key, out var other) ? other * factor
            : null;
        return score is { } value
            ? new ComponentScore(ToIndex(value, tables.GraphicsReference, ReferenceGraphicsIndex), "Blender Open Data", false)
            : _estimates.GetValueOrDefault(EstimateKey(ComponentKind.Graphics, name, laptop));
    }

    public ComponentScore? Find(ComponentKind kind, string name, bool laptop) =>
        kind == ComponentKind.Processor ? Processor(name) : Graphics(name, laptop);

    /// <summary>The remembered estimate when <see cref="Find"/> relies on it, null when there is a benchmark.</summary>
    public ComponentScore? FindEstimate(ComponentKind kind, string name, bool laptop) =>
        _estimates.TryGetValue(EstimateKey(kind, name, laptop), out var estimate) && ReferenceEquals(Find(kind, name, laptop), estimate) ? estimate : null;

    /// <summary>Remembers an estimate for a component without benchmark (e.g. from the AI), for all later lookups.</summary>
    /// <remarks>Graphics chips are remembered per form factor: a laptop chip is slower than its desktop namesake.</remarks>
    public void AddEstimate(ComponentKind kind, string name, bool laptop, ComponentScore score) =>
        _estimates[EstimateKey(kind, name, laptop)] = score with { IsEstimate = true };

    /// <summary>Benchmarked reference components with their index, to anchor estimates of unknown ones.</summary>
    public IReadOnlyList<(string Name, double Index)> References(ComponentKind kind)
    {
        string[] names = kind == ComponentKind.Processor
            ? ["Intel Core i7-2670QM", "Intel Core i5-3317U", "Intel Core i7-4710HQ", "Intel Core i5-8250U", "Intel Core i7-8750H", "Intel Core i5-1135G7", "Intel Core i5-12450H", "AMD Ryzen 7 5800H", "Intel Core i7-12700H", "Apple M2", "Intel Core i9-13980HX"]
            : ["NVIDIA GeForce GT 750M", "NVIDIA GeForce 940MX", "NVIDIA GeForce GTX 960M", "NVIDIA GeForce GTX 1050", "NVIDIA GeForce GTX 1650", "NVIDIA GeForce RTX 3050", "NVIDIA GeForce RTX 3060", "NVIDIA GeForce RTX 4060", "NVIDIA GeForce RTX 4080"];
        return [.. names
            .Select(name => (Name: name, Score: Find(kind, name, laptop: true)))
            .Where(entry => entry.Score is { IsEstimate: false })
            .Select(entry => (entry.Name, Math.Round(entry.Score!.Index, 1)))];
    }

    /// <summary>
    /// Comparable key of a device name: "Intel Core i7-2670QM CPU @ 2.20GHz" and "Intel Core i7-2670QM" → "i72670qm",
    /// "NVIDIA GeForce RTX 3050 6GB Laptop GPU" → "rtx3050".
    /// </summary>
    public static string Key(string name)
    {
        var text = name.ToLowerInvariant();
        text = AtClockRegex().Replace(text, string.Empty);
        text = NoiseRegex().Replace(text, " ");
        return string.Concat(text.Where(char.IsLetterOrDigit));
    }

    private static string EstimateKey(ComponentKind kind, string name, bool laptop) =>
        kind == ComponentKind.Graphics ? $"{kind}:{Key(name)}:{(laptop ? "laptop" : "desktop")}" : $"{kind}:{Key(name)}";

    private static double ToIndex(double score, double reference, double referenceIndex) =>
        referenceIndex * Math.Pow(score / reference, Compression);

    private static Tables Build(BlenderBenchmarkData data)
    {
        var processors = Merge(data.Versions.Select(version => Group(version.Processors, _ => true)).ToList());
        var desktop = Merge(data.Versions.Select(version => Group(version.Graphics, device => !IsLaptopGraphics(device))).ToList());
        var laptop = Merge(data.Versions.Select(version => Group(version.Graphics, IsLaptopGraphics)).ToList());

        var processorReference = processors.GetValueOrDefault(ReferenceProcessor);
        var graphicsReference = laptop.GetValueOrDefault(ReferenceGraphics);
        if (processorReference <= 0 || graphicsReference <= 0)
        {
            throw new InvalidDataException("Blender Open Data lacks the reference devices (Core i5-12450H, laptop RTX 3050).");
        }

        return new Tables(data.Retrieved, processors, desktop, laptop, processorReference, graphicsReference);
    }

    /// <summary>One score per key and version: the device name with the most benchmarks wins (e.g. over "Max-Q" or OEM variants).</summary>
    private static Dictionary<string, double> Group(IEnumerable<(string Device, double Score, int Samples)> rows, Func<string, bool> include) =>
        rows.Where(row => row.Score > 0 && include(row.Device) && !row.Device.Contains("(GPU -", StringComparison.Ordinal))
            .GroupBy(row => Key(row.Device))
            .Where(group => group.Key.Length > 0)
            .ToDictionary(group => group.Key, group => group.MaxBy(row => row.Samples).Score, StringComparer.Ordinal);

    /// <summary>
    /// Versions newest first. Each older version fills the gaps, converted by the median ratio over shared devices.
    /// </summary>
    private static Dictionary<string, double> Merge(IReadOnlyList<Dictionary<string, double>> versions)
    {
        var merged = new Dictionary<string, double>(versions.Count > 0 ? versions[0] : [], StringComparer.Ordinal);
        foreach (var older in versions.Skip(1))
        {
            var ratios = older.Where(pair => merged.ContainsKey(pair.Key)).Select(pair => merged[pair.Key] / pair.Value).ToList();
            if (ratios.Count < 10)
            {
                continue;
            }

            var factor = Median(ratios);
            foreach (var (key, score) in older)
            {
                merged.TryAdd(key, score * factor);
            }
        }

        return merged;
    }

    private static bool IsLaptopGraphics(string device) =>
        LaptopGraphicsRegex().IsMatch(device);

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static BlenderBenchmarkData LoadSnapshot()
    {
        using var stream = typeof(ComponentPerformanceIndex).Assembly.GetManifestResourceStream("LowBaller.Application.Valuation.Data.blender-opendata.json")
            ?? throw new InvalidOperationException("Blender Open Data snapshot is missing.");
        using var json = JsonDocument.Parse(stream);
        return Parse(json.RootElement);
    }

    /// <summary>Reads the snapshot format: { retrieved, versions: [ { version, cpu: [[name, score, n]], gpu: [...] } ] }.</summary>
    public static BlenderBenchmarkData Parse(JsonElement root)
    {
        static List<(string, double, int)> Rows(JsonElement array) =>
            [.. array.EnumerateArray().Select(row => (row[0].GetString() ?? string.Empty, row[1].GetDouble(), row[2].GetInt32()))];

        return new BlenderBenchmarkData(
            root.GetProperty("retrieved").GetString() ?? "unbekannt",
            [.. root.GetProperty("versions").EnumerateArray().Select(version => new BlenderVersionData(
                version.GetProperty("version").GetString() ?? string.Empty,
                Rows(version.GetProperty("cpu")),
                Rows(version.GetProperty("gpu"))))]);
    }

    /// <summary>Reads one datatables answer of opendata.blender.org/benchmarks/query (columns name, median, count).</summary>
    public static List<(string Device, double Score, int Samples)> ParseQueryRows(JsonElement root) =>
        [.. root.GetProperty("rows").EnumerateArray()
            .Where(row => row.GetArrayLength() >= 3 && row[1].ValueKind == JsonValueKind.Number)
            .Select(row => (row[0].GetString() ?? string.Empty, row[1].GetDouble(), row[2].ValueKind == JsonValueKind.Number ? row[2].GetInt32() : 1))];

    private sealed record Tables(
        string Retrieved,
        Dictionary<string, double> Processors,
        Dictionary<string, double> DesktopGraphics,
        Dictionary<string, double> LaptopGraphics,
        double ProcessorReference,
        double GraphicsReference);

    [GeneratedRegex(@"@.*$", RegexOptions.CultureInvariant)]
    private static partial Regex AtClockRegex();

    [GeneratedRegex(@"\(r\)|\(tm\)|\b(?:intel|core|amd|nvidia|geforce|radeon|cpu|processor|with radeon graphics|with max-q design|max-q|laptop gpu|laptop|mobile|graphics|gpu|oem|\d+\s*gb|\d+-core|apu)\b", RegexOptions.CultureInvariant)]
    private static partial Regex NoiseRegex();

    [GeneratedRegex(@"Laptop GPU|Max-Q|Mobile|\d{3,4}M\b|\b\d{3}MX\b|\bMX\s?\d{3}\b|RX \d{4}[MS]\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaptopGraphicsRegex();

    [GeneratedRegex(@"i(?<tier>[3579])\s*\((?<gen>\d{1,2})\. Gen\)", RegexOptions.CultureInvariant)]
    private static partial Regex IntelGenerationRegex();
}
