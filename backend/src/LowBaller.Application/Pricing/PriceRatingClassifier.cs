using LowBaller.Domain.Valuation;
using Microsoft.Extensions.Options;

namespace LowBaller.Application.Pricing;

public interface IPriceRatingClassifier
{
    /// <summary>Percent deviation of the asking price from the market value, e.g. +7.7.</summary>
    double? ComputeDeviationPercent(decimal? askingPrice, decimal? marketValue);

    PriceRating Classify(decimal? askingPrice, ValuationResult valuation);
}

public sealed class PriceRatingClassifier(IOptions<PriceRatingOptions> options) : IPriceRatingClassifier
{
    private readonly PriceRatingOptions _options = options.Value;

    public double? ComputeDeviationPercent(decimal? askingPrice, decimal? marketValue)
    {
        if (askingPrice is null or <= 0 || marketValue is null or <= 0)
        {
            return null;
        }

        return Math.Round((double)((askingPrice.Value - marketValue.Value) / marketValue.Value * 100), 1);
    }

    public PriceRating Classify(decimal? askingPrice, ValuationResult valuation)
    {
        ArgumentNullException.ThrowIfNull(valuation);
        var deviation = ComputeDeviationPercent(askingPrice, valuation.EstimatedMarketValue);
        if (valuation.Status != ValuationStatus.Estimated || deviation is null || valuation.ConfidenceScore < _options.MinimumConfidence)
        {
            return PriceRating.InsufficientData;
        }

        if (deviation <= _options.ExceptionallyCheapMaxDeviation)
        {
            return valuation.ConfidenceScore >= _options.ExceptionallyCheapMinimumConfidence
                ? PriceRating.ExceptionallyCheap
                : PriceRating.Cheap;
        }

        if (deviation <= _options.CheapMaxDeviation)
        {
            return PriceRating.Cheap;
        }

        if (deviation < _options.MarketPriceMaxDeviation)
        {
            return PriceRating.MarketPrice;
        }

        return deviation < _options.SlightlyOverpricedMaxDeviation
            ? PriceRating.SlightlyOverpriced
            : PriceRating.HeavilyOverpriced;
    }
}
