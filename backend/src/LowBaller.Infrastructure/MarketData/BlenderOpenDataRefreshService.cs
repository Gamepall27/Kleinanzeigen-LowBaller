using System.Text.Json;
using LowBaller.Application.Valuation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.MarketData;

public sealed class BlenderOpenDataOptions
{
    public const string SectionName = "BlenderOpenData";

    /// <summary>Download current medians from opendata.blender.org at start and then weekly. Off: the shipped snapshot is used.</summary>
    public bool RefreshOnline { get; set; } = true;

    public Uri BaseUrl { get; set; } = new("https://opendata.blender.org/");

    /// <summary>Blender versions to read, newest first; older versions fill in old hardware.</summary>
    public string[] Versions { get; set; } = ["4.5.0", "4.2.0", "3.6.0", "3.3.0"];

    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromDays(7);
}

/// <summary>
/// Keeps <see cref="ComponentPerformanceIndex"/> current with the medians published by Blender Open Data (CC0).
/// The application starts with the shipped snapshot; a failed download keeps whatever data is loaded.
/// </summary>
public sealed class BlenderOpenDataRefreshService(
    IHttpClientFactory httpClientFactory,
    ComponentPerformanceIndex index,
    IOptions<BlenderOpenDataOptions> options,
    TimeProvider timeProvider,
    ILogger<BlenderOpenDataRefreshService> logger) : BackgroundService
{
    public const string HttpClientName = "BlenderOpenData";

    private const string GraphicsComputeTypes = "compute_type=OPTIX&compute_type=CUDA&compute_type=HIP&compute_type=METAL&compute_type=ONEAPI";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.RefreshOnline)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var data = await DownloadAsync(settings, stoppingToken).ConfigureAwait(false);
                index.Load(data);
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Blender Open Data loaded: {Devices} devices", index.DeviceCount);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    logger.LogWarning(exception, "Blender Open Data could not be refreshed; using the data already loaded ({Retrieved})", index.DataRetrieved);
                }
            }

            await Task.Delay(settings.RefreshInterval, timeProvider, stoppingToken).ConfigureAwait(false);
        }
    }

    internal async Task<BlenderBenchmarkData> DownloadAsync(BlenderOpenDataOptions settings, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        var versions = new List<BlenderVersionData>();
        foreach (var version in settings.Versions)
        {
            var processors = await QueryAsync(client, settings.BaseUrl, $"compute_type=CPU&blender_version={Uri.EscapeDataString(version)}", cancellationToken).ConfigureAwait(false);
            var graphics = await QueryAsync(client, settings.BaseUrl, $"{GraphicsComputeTypes}&blender_version={Uri.EscapeDataString(version)}", cancellationToken).ConfigureAwait(false);
            if (processors.Count > 0 || graphics.Count > 0)
            {
                versions.Add(new BlenderVersionData(version, processors, graphics));
            }
        }

        return new BlenderBenchmarkData(timeProvider.GetUtcNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), versions);
    }

    private static async Task<List<(string Device, double Score, int Samples)>> QueryAsync(HttpClient client, Uri baseUrl, string filter, CancellationToken cancellationToken)
    {
        var uri = new Uri(baseUrl, $"benchmarks/query/?{filter}&group_by=device_name&response_type=datatables");
        using var response = await client.GetAsync(uri, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
        return ComponentPerformanceIndex.ParseQueryRows(json.RootElement);
    }
}
