using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LowBaller.Application.Abstractions;
using LowBaller.Domain.Products;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Recognises the product of a listing with a local model served by Ollama (native <c>/api/chat</c>).
/// Same prompt and schema as the Claude provider; the JSON schema is enforced by Ollama's structured outputs
/// (<c>format</c>) and the answer is validated again by <c>ProductIdentificationService</c>.
/// </summary>
public sealed class OllamaProductExtractionProvider : IProductExtractionAiProvider, IDisposable
{
    public const string HttpClientName = "Ollama";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<OllamaProductExtractionProvider> _logger;
    private readonly OllamaOptions _options;
    private readonly SemaphoreSlim _gate;
    private string? _systemPrompt;

    public OllamaProductExtractionProvider(
        IHttpClientFactory httpClientFactory,
        IOptions<OllamaOptions> options,
        ILogger<OllamaProductExtractionProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _options = options.Value;
        _gate = new SemaphoreSlim(Math.Max(1, _options.MaxConcurrentRequests));
    }

    public string Name => $"Ollama {_options.Model}";

    public bool IsEnabled => _options.IsConfigured && _options.EnableProductRecognition;

    public async Task<AiExtractionResult?> ExtractAsync(
        UntrustedListingText listing,
        IReadOnlyList<CatalogProduct> candidates,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(candidates);
        if (!IsEnabled)
        {
            return null;
        }

        var request = new ChatRequest(
            _options.Model,
            [
                new ChatMessage("system", _systemPrompt ??= ProductExtractionPrompt.BuildSystemPrompt(candidates)),
                new ChatMessage("user", ProductExtractionPrompt.FormatListing(listing)),
            ],
            Stream: false,
            Format: ProductExtractionPrompt.Schema,
            Think: _options.Think,
            KeepAlive: _options.KeepAlive,
            Options: new ModelOptions(Temperature: 0, NumCtx: _options.ContextLength));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The request timeout starts once a slot is free; time spent queueing does not count.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.RequestTimeout);

            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client
                .PostAsJsonAsync(new Uri(_options.BaseUrl!, "api/chat"), request, SerializerOptions, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                throw new HttpRequestException(
                    $"Ollama answered HTTP {(int)response.StatusCode}: {Truncate(error, 300)}", null, response.StatusCode);
            }

            var answer = await response.Content.ReadFromJsonAsync<ChatResponse>(SerializerOptions, timeout.Token).ConfigureAwait(false);
            var content = answer?.Message?.Content;
            if (string.IsNullOrWhiteSpace(content))
            {
                _logger.LogInformation("Ollama returned an empty answer for the product extraction");
                return null;
            }

            return ProductExtractionPrompt.Parse(StripCodeFence(content));
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Ollama did not answer within {_options.RequestTimeout.TotalSeconds:0} s.", exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    /// <summary>Small models sometimes wrap JSON in a Markdown code fence despite the schema.</summary>
    internal static string StripCodeFence(string content)
    {
        var text = content.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstLineEnd = text.IndexOf('\n', StringComparison.Ordinal);
        var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        return firstLineEnd >= 0 && lastFence > firstLineEnd ? text[(firstLineEnd + 1)..lastFence].Trim() : text;
    }

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];

    private sealed record ChatRequest(
        string Model,
        IReadOnlyList<ChatMessage> Messages,
        bool Stream,
        object Format,
        bool Think,
        [property: JsonPropertyName("keep_alive")] string KeepAlive,
        ModelOptions Options);

    private sealed record ChatMessage(string Role, string Content);

    private sealed record ModelOptions(double Temperature, [property: JsonPropertyName("num_ctx")] int NumCtx);

    private sealed record ChatResponse(ChatResponseMessage? Message);

    private sealed record ChatResponseMessage(string? Role, string? Content);
}
