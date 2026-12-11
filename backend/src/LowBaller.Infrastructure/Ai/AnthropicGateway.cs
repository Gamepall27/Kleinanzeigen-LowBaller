using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Shared Claude client with a concurrency limit, so a page full of listings cannot fan out into dozens of
/// parallel requests. Refusals are retried server-side on a fallback model (server-side fallback beta).
/// </summary>
public sealed class AnthropicGateway : IDisposable
{
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    private readonly Lazy<AnthropicClient> _client;
    private readonly SemaphoreSlim _gate;

    public AnthropicGateway(IOptions<AnthropicOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options.Value;
        _gate = new SemaphoreSlim(Math.Max(1, Options.MaxConcurrentRequests));
        _client = new Lazy<AnthropicClient>(() => new AnthropicClient { ApiKey = Options.ApiKey });
    }

    public AnthropicOptions Options { get; }

    public async Task<BetaMessage> CreateAsync(MessageCreateParams parameters, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The request timeout starts once a slot is free; time spent queueing does not count.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Options.RequestTimeout);
            return await _client.Value.Beta.Messages.Create(parameters, timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
