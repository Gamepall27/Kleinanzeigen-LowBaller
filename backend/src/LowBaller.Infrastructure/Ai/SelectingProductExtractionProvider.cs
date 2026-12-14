using LowBaller.Application.Abstractions;
using LowBaller.Domain.Products;
using LowBaller.Infrastructure.Ai.Runtime;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// The product recognition of the current AI mode. The mode can be switched while the server runs (extension popup),
/// so the provider is chosen per request instead of once at start.
/// </summary>
public sealed class SelectingProductExtractionProvider(
    AiStatusService status,
    OllamaProductExtractionProvider ollama,
    AnthropicProductExtractionProvider claude) : IProductExtractionAiProvider
{
    public string Name => Current?.Name ?? "keine KI";

    public bool IsEnabled => Current?.IsEnabled == true;

    /// <summary>The provider of the current mode, or null when no AI is set up.</summary>
    public IProductExtractionAiProvider? Current => status.ActiveBackend switch
    {
        AiMode.Local => ollama,
        AiMode.Anthropic => claude,
        _ => null,
    };

    public Task<AiExtractionResult?> ExtractAsync(
        UntrustedListingText listing,
        IReadOnlyList<CatalogProduct> candidates,
        CancellationToken cancellationToken) =>
        Current is { IsEnabled: true } provider
            ? provider.ExtractAsync(listing, candidates, cancellationToken)
            : Task.FromResult<AiExtractionResult?>(null);
}
