namespace LowBaller.Domain.Products;

/// <summary>
/// Normalised condition scale. Ordered from best to worst.
/// </summary>
public enum ItemCondition
{
    Unknown,
    New,
    LikeNew,
    VeryGood,
    Good,
    Acceptable,
    Defective,
}
