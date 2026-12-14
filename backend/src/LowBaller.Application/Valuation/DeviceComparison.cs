using LowBaller.Application.Identification;
using LowBaller.Domain.Products;

namespace LowBaller.Application.Valuation;

/// <summary>
/// Compares a laptop or PC with a comparable offer by its components. Three kinds of comparables, weighted
/// differently:
/// <list type="bullet">
/// <item>same model, same configuration: the best evidence;</item>
/// <item>same model, other configuration (e.g. RTX 3060 instead of 3050): strong evidence after converting the
/// price to the target's performance;</item>
/// <item>other model or brand with similarly strong components: weaker evidence, also converted.</item>
/// </list>
/// Devices whose performance differs too much, or whose components cannot be read, are excluded.
/// </summary>
public sealed record DeviceComparison(double Similarity, double PriceFactor, string Match, string? ExclusionReason)
{
    public const string SameModelSameConfiguration = "Gleiches Modell, gleiche Konfiguration";
    public const string SameModelOtherConfiguration = "Gleiches Modell, andere Konfiguration";
    public const string OtherModelSimilarConfiguration = "Anderes Modell, ähnliche Konfiguration";

    /// <summary>How strongly the price follows performance: +10 % performance ≈ +6.5 % price.</summary>
    private const double PriceElasticity = 0.65;

    /// <summary>Largest performance ratio still compared (either direction).</summary>
    private const double MaximumPerformanceRatio = 1.6;

    public static DeviceComparison Compare(ProductIdentification target, string comparableTitle)
    {
        ArgumentNullException.ThrowIfNull(target);
        var specs = target.Specs ?? throw new ArgumentException("Target has no configuration.", nameof(target));
        // Laptop and desktop graphics of the same name differ in performance: the offer's own type counts. Only a title
        // that does not tell is assumed to be the same type as the target.
        var isLaptop = DeviceSpecExtractor.DetectLaptop(comparableTitle) ?? target.Category == ProductCategory.Laptop;
        var other = DeviceSpecExtractor.Describe(comparableTitle, isLaptop);

        var sameModel = target.Model is { } model && other.ModelLine is { } line && SameText(model, line)
            && (target.Manufacturer is null || other.Brand is null || SameText(target.Manufacturer, other.Brand));
        var sameGpu = specs.Gpu is not null && other.Specs.Gpu is not null && SameText(specs.Gpu, other.Specs.Gpu);
        var sameCpu = specs.Cpu is not null && other.Specs.Cpu is not null
            && DeviceSpecExtractor.MayBeSameProcessor(specs.Cpu, other.Specs.Cpu);
        var sameConfiguration = (specs.Gpu is null ? other.Specs.Gpu is null : sameGpu) && (specs.Cpu is null || sameCpu)
            && (specs.RamGb is null || other.Specs.RamGb is null || specs.RamGb == other.Specs.RamGb);
        var match = sameModel
            ? sameConfiguration ? SameModelSameConfiguration : SameModelOtherConfiguration
            : OtherModelSimilarConfiguration;

        if (specs.Gpu is not null && other.Specs.Gpu is null && other.Specs.Cpu is null)
        {
            return new DeviceComparison(0, 1, match, "Konfiguration nicht erkennbar");
        }

        // A graphics card has nearly the performance index of a laptop with that card, but not its price.
        if (DeviceSpecExtractor.LooksLikeStandaloneComponent(comparableTitle, other))
        {
            return new DeviceComparison(0, 1, match, "Einzelne Komponente, kein vollständiges Gerät");
        }

        var ratio = PerformanceRatio(specs, other.Specs);
        if (ratio is null)
        {
            // Same components where they can be read, but no performance figure (unknown GPU model): compare 1:1.
            return sameConfiguration
                ? new DeviceComparison(sameModel ? 0.9 : 0.5, 1, match, null)
                : new DeviceComparison(0, 1, match, "Konfiguration nicht vergleichbar");
        }

        if (ratio > MaximumPerformanceRatio || ratio < 1 / MaximumPerformanceRatio)
        {
            return new DeviceComparison(0, 1, match, ratio > 1 ? "Deutlich schwächere Komponenten" : "Deutlich stärkere Komponenten");
        }

        // The closer the performance, the more the comparable counts; a converted price is less certain.
        var closeness = Math.Max(0.3, 1 - (Math.Abs(Math.Log(ratio.Value)) * 1.5));
        var baseSimilarity = match switch
        {
            SameModelSameConfiguration => 1.0,
            SameModelOtherConfiguration => 0.8,
            _ => sameGpu ? 0.65 : 0.5,
        };

        var priceFactor = Math.Pow(ratio.Value, PriceElasticity) * MemoryFactor(specs.RamGb, other.Specs.RamGb);
        return new DeviceComparison(baseSimilarity * closeness, priceFactor, match, null);
    }

    /// <summary>Target performance divided by the comparable's, or null when one of them is unknown.</summary>
    private static double? PerformanceRatio(DeviceSpecs target, DeviceSpecs other)
    {
        if (target.GpuScore is not null && other.GpuScore is not null)
        {
            return target.PerformanceScore / other.PerformanceScore;
        }

        if (target.Gpu is not null && other.Gpu is null && other.CpuScore is not null)
        {
            // A device without a named graphics card in its title usually has integrated graphics.
            return target.PerformanceScore / other.PerformanceScore;
        }

        if (target.Gpu is null && target.CpuScore is not null && other.GpuScore is not null)
        {
            // The reverse: the comparable's graphics card is part of its price.
            return target.PerformanceScore / other.PerformanceScore;
        }

        // Graphics without a performance figure: compare the processors alone.
        return target.CpuScore is { } cpu && other.CpuScore is { } otherCpu ? cpu / otherCpu : null;
    }

    /// <summary>Doubling the RAM is worth about 8 % in used-laptop prices.</summary>
    private static double MemoryFactor(int? target, int? other) =>
        target is { } t && other is { } o && t != o ? Math.Pow((double)t / o, 0.12) : 1;

    private static bool SameText(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.Ordinal);

    private static string Normalize(string value) =>
        string.Concat(TextNormalizer.Tokenize(value));
}
