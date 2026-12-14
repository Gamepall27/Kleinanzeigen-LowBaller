using Microsoft.Extensions.Options;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Limits the requests to the local model to <see cref="OllamaOptions.MaxConcurrentRequests"/>, shared by product
/// recognition and performance estimates. The request timeout starts once a slot is free; queueing does not count.
/// </summary>
public sealed class OllamaRequestGate(IOptions<OllamaOptions> options) : IDisposable
{
    private readonly SemaphoreSlim _slots = new(Math.Max(1, options.Value.MaxConcurrentRequests));
    private readonly TimeSpan _requestTimeout = options.Value.RequestTimeout;

    /// <exception cref="TimeoutException">The request took longer than the request timeout.</exception>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_requestTimeout);
            return await request(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Ollama did not answer within {_requestTimeout.TotalSeconds:0} s.", exception);
        }
        finally
        {
            _slots.Release();
        }
    }

    public void Dispose() => _slots.Dispose();
}
