using LowBaller.Application.Valuation;
using LowBaller.Domain.Valuation;

namespace LowBaller.Application.Pricing;

/// <summary>Price recommendations for negotiating. All values are heuristic suggestions.</summary>
public sealed record NegotiationRecommendation
{
    /// <summary>Opening offer that is low but still defensible.</summary>
    public required decimal AggressiveOffer { get; init; }

    /// <summary>Offer that is likely to be accepted.</summary>
    public required decimal RecommendedOffer { get; init; }

    /// <summary>Price that matches the estimated market value.</summary>
    public required decimal FairPrice { get; init; }

    /// <summary>Highest price that still makes economic sense (upper end of the market range).</summary>
    public required decimal MaximumEconomicPrice { get; init; }

    /// <summary>Estimated price achievable when reselling privately.</summary>
    public required decimal EstimatedResaleValue { get; init; }
}

public interface INegotiationService
{
    NegotiationRecommendation? Recommend(decimal? askingPrice, ValuationResult valuation);
}

public sealed class NegotiationService : INegotiationService
{
    public NegotiationRecommendation? Recommend(decimal? askingPrice, ValuationResult valuation)
    {
        ArgumentNullException.ThrowIfNull(valuation);
        if (valuation.Status != ValuationStatus.Estimated
            || valuation.EstimatedMarketValue is not { } estimate
            || valuation.LowerMarketValue is not { } lower
            || valuation.UpperMarketValue is not { } upper)
        {
            return null;
        }

        var reference = askingPrice is > 0 ? Math.Min(askingPrice.Value, upper) : estimate;
        var aggressive = Math.Min(reference * 0.80m, lower * 0.90m);
        var recommended = Math.Min(reference * 0.92m, estimate * 0.95m);
        var fair = askingPrice is > 0 ? Math.Min(askingPrice.Value, estimate) : estimate;
        var maximum = askingPrice is > 0 ? Math.Min(askingPrice.Value, upper) : upper;

        return new NegotiationRecommendation
        {
            AggressiveOffer = Round(aggressive),
            RecommendedOffer = Round(Math.Max(recommended, aggressive)),
            FairPrice = Round(fair),
            MaximumEconomicPrice = Round(maximum),
            EstimatedResaleValue = Round(estimate),
        };
    }

    private static decimal Round(decimal value) => MarketValuationService.RoundPrice((double)value);
}
