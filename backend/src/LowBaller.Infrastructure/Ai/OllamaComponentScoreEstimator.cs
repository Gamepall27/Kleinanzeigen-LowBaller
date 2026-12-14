using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LowBaller.Application.Abstractions;
using LowBaller.Application.Valuation;
using Microsoft.Extensions.Logging;
using LowBaller.Infrastructure.Ai.Runtime;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Places a processor or graphics chip without Blender benchmark among benchmarked reference components, using the
/// local model. The model only ranks the chip relative to the references (release year, class, cores); it never sees
/// a listing text, only the component name read by the rules. Answers outside the plausible range are discarded.
/// </summary>
public sealed class OllamaComponentScoreEstimator(
    IHttpClientFactory httpClientFactory,
    IOptions<OllamaOptions> options,
    OllamaRequestGate gate,
    ILogger<OllamaComponentScoreEstimator> logger,
    AiStatusService? status = null) : IComponentScoreEstimator
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly object Schema = new
    {
        type = "object",
        properties = new
        {
            known = new { type = "boolean" },
            index = new { type = "number" },
            closest_reference = new { type = "string" },
        },
        required = new[] { "known", "index", "closest_reference" },
    };

    private readonly OllamaOptions _options = options.Value;

    /// <summary>Only with the local model: in Anthropic mode Ollama is not started for this.</summary>
    public bool IsEnabled => _options.IsConfigured && (status is null || status.ActiveBackend == AiMode.Local);

    public string Name => $"KI-Schätzung, Ollama {_options.Model}";

    public async Task<ComponentScore?> EstimateAsync(
        ComponentKind kind,
        string component,
        bool laptop,
        IReadOnlyList<(string Name, double Index)> references,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(references);
        if (!IsEnabled || references.Count < 3)
        {
            return null;
        }

        var request = new
        {
            model = _options.Model,
            messages = new[]
            {
                new { role = "system", content = BuildPrompt(kind, laptop, references) },
                new { role = "user", content = component },
            },
            stream = false,
            format = Schema,
            think = _options.Think,
            keep_alive = _options.KeepAlive,
            options = new { temperature = 0, num_ctx = 4096 },
        };

        if (status is not null)
        {
            await status.Ollama.EnsureReadyAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await gate.RunAsync(async token =>
            {
                var client = httpClientFactory.CreateClient(OllamaProductExtractionProvider.HttpClientName);
                using var response = await client.PostAsJsonAsync(new Uri(_options.BaseUrl!, "api/chat"), request, SerializerOptions, token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var answer = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false), cancellationToken: token).ConfigureAwait(false);
                var content = answer.RootElement.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var text) ? text.GetString() : null;
                return content is null ? null : Parse(OllamaProductExtractionProvider.StripCodeFence(content), references, Name);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation(exception, "Unreadable performance estimate for {Component}", component);
            }

            return null;
        }
    }

    internal static string BuildPrompt(ComponentKind kind, bool laptop, IReadOnlyList<(string Name, double Index)> references)
    {
        var what = kind == ComponentKind.Processor ? "processor (CPU)" : $"{(laptop ? "laptop " : string.Empty)}graphics chip (GPU)";
        var list = new StringBuilder();
        foreach (var (name, index) in references.OrderBy(reference => reference.Index))
        {
            list.Append(CultureInfo.InvariantCulture, $"- {name}: {index:0.#}\n");
        }

        return $"""
            You rate the performance of a {what} on a relative index. These reference components were benchmarked
            (Blender render benchmark, compressed: twice the speed is about 1.46 times the index):
            {list}
            The user names one component. Place it on the same scale by comparing it with the references: release year,
            architecture, cores and threads, clock, and for graphics chips shader units and power class. Older and weaker
            chips may score below the lowest reference. Answer only with JSON: known (false if you do not recognise the
            component), index (number), closest_reference (the reference most similar in performance).
            """;
    }

    internal static ComponentScore? Parse(string json, IReadOnlyList<(string Name, double Index)> references, string source)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("known", out var known) || known.ValueKind != JsonValueKind.True
            || !root.TryGetProperty("index", out var indexElement) || indexElement.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        // Plausible range: a quarter of the weakest reference up to twice the strongest.
        var index = indexElement.GetDouble();
        var lowest = references.Min(reference => reference.Index);
        var highest = references.Max(reference => reference.Index);
        if (double.IsNaN(index) || index < lowest / 4 || index > highest * 2)
        {
            return null;
        }

        var closest = root.TryGetProperty("closest_reference", out var reference) ? reference.GetString() : null;
        var label = string.IsNullOrWhiteSpace(closest) || closest.Length > 60 ? source : $"{source}, ähnlich {closest}";
        return new ComponentScore(Math.Round(index, 1), label, IsEstimate: true);
    }
}
