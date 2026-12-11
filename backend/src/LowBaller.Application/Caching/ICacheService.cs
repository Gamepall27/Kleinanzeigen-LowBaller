namespace LowBaller.Application.Caching;

/// <summary>
/// Typed cache facade. Cache failures must never break an analysis; implementations log and continue.
/// </summary>
public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken)
        where T : class;

    Task SetAsync<T>(string key, T value, TimeSpan timeToLive, CancellationToken cancellationToken)
        where T : class;
}
