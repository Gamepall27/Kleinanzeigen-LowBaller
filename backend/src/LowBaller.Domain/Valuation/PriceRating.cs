namespace LowBaller.Domain.Valuation;

/// <summary>
/// Classification of an asking price relative to the estimated market value.
/// </summary>
public enum PriceRating
{
    InsufficientData,
    ExceptionallyCheap,
    Cheap,
    MarketPrice,
    SlightlyOverpriced,
    HeavilyOverpriced,
}
