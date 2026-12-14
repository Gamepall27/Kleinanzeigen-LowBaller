using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Shared Claude client with a concurrency limit, so a page full of listings cannot fan out into dozens of
/// parallel requests. Refusals are retried server-side on a fallback model (server-side fallback beta).
/// The key and the AI mode can change while the server runs; the client is rebuilt when the key changes.
/// </summary>
public sealed class AnthropicGateway : IDisposable
{
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    private readonly IOptionsMonitor<AnthropicOptions> _options;
    private readonly IOptionsMonitor<AiOptions>? _aiOptions;
    private readonly SemaphoreSlim _gate;
    private readonly Lock _clientLock = new();
    private (string? Key, AnthropicClient Client)? _client;

    public AnthropicGateway(IOptionsMonitor<AnthropicOptions> options, IOptionsMonitor<AiOptions>? aiOptions = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _aiOptions = aiOptions;
        _gate = new SemaphoreSlim(Math.Max(1, options.CurrentValue.MaxConcurrentRequests));
    }

    public AnthropicOptions Options => _options.CurrentValue;

    /// <summary>A key is set and the AI mode allows Claude (not "local").</summary>
    public bool IsActive => Options.IsConfigured && _aiOptions?.CurrentValue.Mode != AiMode.Local;

    public async Task<BetaMessage> CreateAsync(MessageCreateParams parameters, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The request timeout starts once a slot is free; time spent queueing does not count.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Options.RequestTimeout);
            return await GetClient().Beta.Messages.Create(parameters, timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private AnthropicClient GetClient()
    {
        var key = Options.ApiKey;
        lock (_clientLock)
        {
            if (_client is not { } cached || cached.Key != key)
            {
                _client = (key, new AnthropicClient { ApiKey = key });
            }

            return _client.Value.Client;
        }
    }

    public void Dispose() => _gate.Dispose();
}
