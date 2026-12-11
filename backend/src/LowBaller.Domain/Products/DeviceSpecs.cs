namespace LowBaller.Domain.Products;

/// <summary>
/// Configuration of a computer (laptop, PC) read from title and description, e.g. "Intel Core i5-12450H",
/// "NVIDIA GeForce RTX 3050", 16 GB RAM, 512 GB SSD, 15.6 inch. Scores are relative performance indices derived from
/// Blender Open Data benchmarks, used to compare devices with similarly strong components.
/// </summary>
public sealed record DeviceSpecs
{
    public string? Cpu { get; init; }
    public string? Gpu { get; init; }
    public int? RamGb { get; init; }
    public int? StorageGb { get; init; }
    public double? DisplayInches { get; init; }
    public int? RefreshRateHz { get; init; }

    /// <summary>Relative CPU performance index (Core i5-12450H = 50), from Blender Open Data or an estimate.</summary>
    public double? CpuScore { get; init; }

    /// <summary>Where <see cref="CpuScore"/> comes from, e.g. "Blender Open Data" or "KI-Schätzung (Ollama qwen3.5:4b)".</summary>
    public string? CpuScoreSource { get; init; }

    /// <summary>Relative GPU performance index (laptop RTX 3050 = 45). Null for integrated graphics or an unknown chip.</summary>
    public double? GpuScore { get; init; }

    public string? GpuScoreSource { get; init; }

    public bool HasProcessorOrGraphics => Cpu is not null || Gpu is not null;

    /// <summary>Combined index: graphics weigh more than the processor, as they do in used gaming laptop prices.</summary>
    public double? PerformanceScore => (CpuScore, GpuScore) switch
    {
        ({ } cpu, { } gpu) => (0.6 * gpu) + (0.4 * cpu),
        (null, { } gpu) => gpu,
        ({ } cpu, null) => (0.6 * IntegratedGraphicsScore) + (0.4 * cpu),
        _ => null,
    };

    /// <summary>Performance index assumed for integrated graphics.</summary>
    public const double IntegratedGraphicsScore = 8;
}
