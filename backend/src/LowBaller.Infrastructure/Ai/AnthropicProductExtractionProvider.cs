using Anthropic.Models.Beta.Messages;
using LowBaller.Application.Abstractions;
using LowBaller.Domain.Products;
using Microsoft.Extensions.Logging;

namespace LowBaller.Infrastructure.Ai;

/// <summary>
/// Recognises the product of a listing with Claude. The model either picks a catalog id or describes a product
/// outside the catalog. The listing text is passed as delimited, untrusted data; the answer is constrained by a
/// JSON schema (structured outputs) and validated again by <c>ProductIdentificationService</c>.
/// </summary>
public sealed class AnthropicProductExtractionProvider(AnthropicGateway gateway, ILogger<AnthropicProductExtractionProvider> logger)
    : IProductExtractionAiProvider
{
    private string? _systemPrompt;

    public string Name => "Claude";

    public bool IsEnabled => gateway.Options.IsConfigured && gateway.Options.EnableProductRecognition;

    public async Task<AiExtractionResult?> ExtractAsync(
        UntrustedListingText listing,
        IReadOnlyList<CatalogProduct> candidates,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(candidates);

        var response = await gateway.CreateAsync(new MessageCreateParams
        {
            Model = gateway.Options.Model,
            MaxTokens = 4000,
            Betas = [AnthropicGateway.FallbackBeta],
            Fallbacks = new Default(),
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Low,
                Format = new BetaJsonOutputFormat { Schema = ProductExtractionPrompt.Schema },
            },
            System = new List<BetaTextBlockParam>
            {
                new() { Text = _systemPrompt ??= ProductExtractionPrompt.BuildSystemPrompt(candidates), CacheControl = new BetaCacheControlEphemeral() },
            },
            Messages = [new BetaUserMessageParam { Content = ProductExtractionPrompt.FormatListing(listing) }],
        }, cancellationToken).ConfigureAwait(false);

        if (response.StopReason == "refusal")
        {
            logger.LogInformation("Claude declined the product extraction");
            return null;
        }

        var text = string.Concat(response.Content.Select(block => block.Value).OfType<BetaTextBlock>().Select(block => block.Text));
        return ProductExtractionPrompt.Parse(text);
    }
}
