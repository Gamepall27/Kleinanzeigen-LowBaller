using System.Net;
using Microsoft.Extensions.Logging;

namespace LowBaller.Infrastructure.Ai.Runtime;

/// <summary>
/// Checks once per key that the Anthropic key works (a cheap model list request, no tokens are billed), so a wrong key
/// shows up as a clear message in the extension instead of failing every analysis.
/// </summary>
public sealed class AnthropicConnectionCheck(
    AnthropicGateway gateway,
    IHttpClientFactory httpClientFactory,
    ILogger<AnthropicConnectionCheck> logger)
{
    public const string HttpClientName = "AnthropicCheck";

    private readonly Lock _lock = new();
    private (string Key, AiRuntimeStatus Status)? _result;
    private Task? _running;

    /// <summary>Endpoint of the check; replaced in tests.</summary>
    internal Uri ModelsEndpoint { get; set; } = new("https://api.anthropic.com/v1/models?limit=1");

    public AiRuntimeStatus Status
    {
        get
        {
            var key = gateway.Options.ApiKey;
            if (string.IsNullOrWhiteSpace(key))
            {
                return new AiRuntimeStatus(AiRuntimeState.NotConfigured, Message: "Es ist kein Anthropic-Key hinterlegt.");
            }

            lock (_lock)
            {
                if (_running is { IsCompleted: false })
                {
                    return new AiRuntimeStatus(AiRuntimeState.Connecting, Message: "Verbindung zu Anthropic wird aufgebaut …");
                }

                return _result is { } result && result.Key == key
                    ? result.Status
                    : new AiRuntimeStatus(AiRuntimeState.Idle, Message: "Die Verbindung zu Anthropic wird beim ersten Check aufgebaut.");
            }
        }
    }

    public Task StartCheck()
    {
        var key = gateway.Options.ApiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            if (_result is { } result && result.Key == key && result.Status.State == AiRuntimeState.Ready)
            {
                return Task.CompletedTask;
            }

            if (_running is { IsCompleted: false })
            {
                return _running;
            }

            _running = Task.Run(() => CheckAsync(key));
            return _running;
        }
    }

    private async Task CheckAsync(string key)
    {
        AiRuntimeStatus status;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ModelsEndpoint);
            request.Headers.Add("x-api-key", key);
            request.Headers.Add("anthropic-version", "2023-06-01");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await httpClientFactory.CreateClient(HttpClientName).SendAsync(request, timeout.Token).ConfigureAwait(false);
            status = response.StatusCode switch
            {
                _ when response.IsSuccessStatusCode => new AiRuntimeStatus(AiRuntimeState.Ready),
                HttpStatusCode.Unauthorized => new AiRuntimeStatus(AiRuntimeState.Error, Message: "Der Anthropic-Key ist ungültig. Bitte im Popup einen gültigen Key hinterlegen."),
                HttpStatusCode.Forbidden => new AiRuntimeStatus(AiRuntimeState.Error, Message: "Der Anthropic-Key hat keine Berechtigung für die API."),
                _ => new AiRuntimeStatus(AiRuntimeState.Error, Message: $"Anthropic antwortete mit HTTP {(int)response.StatusCode}. Bitte später erneut versuchen."),
            };
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            logger.LogWarning(exception, "Anthropic connection check failed");
            status = new AiRuntimeStatus(AiRuntimeState.Error, Message: "Anthropic ist nicht erreichbar. Besteht eine Internetverbindung?");
        }

        lock (_lock)
        {
            // Shown until the next check; only a successful check is not repeated.
            _result = (key, status);
        }
    }
}
