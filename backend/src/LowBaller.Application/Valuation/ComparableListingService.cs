using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Domain.Valuation;
using Microsoft.Extensions.Options;

namespace LowBaller.Application.Valuation;

public interface IComparableListingService
{
    /// <summary>
    /// Filters, de-duplicates, normalises and weights comparables for a target product.
    /// Excluded comparables are returned with an <see cref="WeightedComparable.ExclusionReason"/>.
    /// </summary>
    IReadOnlyList<WeightedComparable> Prepare(ProductIdentification target, IEnumerable<ComparableListing> comparables, DateTimeOffset now);
}

public sealed class ComparableListingService(IOptions<ValuationOptions> options) : IComparableListingService
{
    private readonly ValuationOptions _options = options.Value;

    public IReadOnlyList<WeightedComparable> Prepare(ProductIdentification target, IEnumerable<ComparableListing> comparables, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(comparables);

        var result = new List<WeightedComparable>();
        var seenIds = new HashSet<(string, string)>();
        var seenContent = new HashSet<(string, PricePointType, string, decimal)>();
        var seenItems = new HashSet<string>(StringComparer.Ordinal);
        var targetIsDefective = target.Condition == ItemCondition.Defective;

        // Directly retrieved data before AI-collected data, so a duplicate found by both keeps the direct one.
        foreach (var listing in comparables.OrderBy(listing => listing.IsAiCollected))
        {
            var effectivePrice = listing.Price + (_options.IncludeShippingInPrice ? listing.ShippingCost ?? 0 : 0);
            var reason = GetExclusionReason(target, listing, effectivePrice, targetIsDefective, now);

            if (reason is null && !seenIds.Add((listing.Source, listing.ExternalId)))
            {
                reason = "Duplikat (gleiche Quelle und ID)";
            }

            if (reason is null && CanonicalItemKey(listing.Url) is { } itemKey && !seenItems.Add(itemKey))
            {
                reason = "Duplikat (gleiches Angebot aus anderer Quelle)";
            }

            if (reason is null && !seenContent.Add((listing.Source, listing.PriceType, listing.Title.Trim().ToUpperInvariant(), listing.Price)))
            {
                reason = "Duplikat (gleicher Titel und Preis)";
            }

            if (reason is not null)
            {
                result.Add(new WeightedComparable
                {
                    Listing = listing,
                    NormalizedPrice = effectivePrice,
                    Weight = 0,
                    Similarity = 0,
                    ExclusionReason = reason,
                });
                continue;
            }

            var device = target.Specs is null ? null : DeviceComparison.Compare(target, listing.Title);
            if (device is { ExclusionReason: { } deviceReason })
            {
                result.Add(new WeightedComparable
                {
                    Listing = listing,
                    NormalizedPrice = effectivePrice,
                    Weight = 0,
                    Similarity = 0,
                    ExclusionReason = deviceReason,
                    Match = device.Match,
                });
                continue;
            }

            var similarity = device?.Similarity ?? ComputeSimilarity(target, listing);
            var ageDays = Math.Max(0, (now - listing.ObservedAt).TotalDays);
            var timeWeight = Math.Pow(0.5, ageDays / _options.TimeDecayHalfLifeDays);
            var sourceWeight = _options.SourceWeights.GetValueOrDefault(listing.PriceType, 0);

            var conditionFactor = _options.ConditionFactors.GetValueOrDefault(listing.Condition, 1);
            var typeAdjustment = _options.PriceTypeAdjustments.GetValueOrDefault(listing.PriceType, 1);
            // A comparable device with stronger or weaker components is converted to the target's performance.
            var normalized = effectivePrice * (decimal)(typeAdjustment / conditionFactor * (device?.PriceFactor ?? 1));

            result.Add(new WeightedComparable
            {
                Listing = listing,
                NormalizedPrice = decimal.Round(normalized, 2),
                Weight = sourceWeight * timeWeight * similarity,
                Similarity = similarity,
                Match = device?.Match,
            });
        }

        return result;
    }

    private string? GetExclusionReason(
        ProductIdentification target,
        ComparableListing listing,
        decimal effectivePrice,
        bool targetIsDefective,
        DateTimeOffset now)
    {
        if (!string.Equals(listing.Currency, "EUR", StringComparison.OrdinalIgnoreCase))
        {
            return $"Währung {listing.Currency} wird nicht unterstützt";
        }

        if (listing.CatalogId is not null && listing.CatalogId != target.CatalogId)
        {
            return "Anderes Modell";
        }

        if (listing.IsAccessoryOnly)
        {
            return "Nur Zubehör";
        }

        if (listing.IsDefective && !targetIsDefective)
        {
            return "Defektes Gerät";
        }

        // Catalog products are compared strictly. For products outside the catalog, other configurations are
        // allowed as similar items with a lower weight (see ComputeSimilarity).
        if (target.StorageGb is not null && listing.StorageGb is not null && listing.StorageGb != target.StorageGb && !target.IsDynamicProduct)
        {
            return "Andere Speicherkonfiguration";
        }

        // Computers are compared by their components (see DeviceComparison), not by how alike the titles are.
        if (target.Specs is null && listing.Similarity is { } providerSimilarity && providerSimilarity < _options.MinimumComparableSimilarity)
        {
            return "Zu unähnliches Produkt";
        }

        if (listing.PriceType == PricePointType.New)
        {
            return "Neupreis (nur Referenz)";
        }

        if (effectivePrice < _options.MinimumPlausiblePrice)
        {
            return "Unrealistischer Preis";
        }

        if ((now - listing.ObservedAt).TotalDays > _options.MaximumComparableAgeDays)
        {
            return "Zu alt";
        }

        return null;
    }

    /// <summary>
    /// Source-independent identity of a marketplace item: eBay item number, otherwise host and path.
    /// "ebay.de/itm/123?x=1" and "ebay.de/itm/Title/123" are the same offer.
    /// </summary>
    internal static string? CanonicalItemKey(Uri? url)
    {
        if (url is null)
        {
            return null;
        }

        var host = url.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? url.Host[4..] : url.Host;
        var segments = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (host.Contains("ebay.", StringComparison.OrdinalIgnoreCase) && segments.Contains("itm", StringComparer.OrdinalIgnoreCase))
        {
            var itemNumber = segments.LastOrDefault(segment => segment.Length >= 9 && segment.All(char.IsDigit));
            if (itemNumber is not null)
            {
                return $"ebay:{itemNumber}";
            }
        }

        return $"{host}{url.AbsolutePath.TrimEnd('/')}".ToUpperInvariant();
    }

    private double ComputeSimilarity(ProductIdentification target, ComparableListing listing)
    {
        var similarity = 1.0;
        if (listing.Similarity is { } providerSimilarity)
        {
            similarity *= Math.Clamp(providerSimilarity, 0, 1);
        }
        else if (listing.CatalogId is null)
        {
            similarity *= 0.6;
        }

        if (target.StorageGb is not null && listing.StorageGb is not null && listing.StorageGb != target.StorageGb)
        {
            similarity *= _options.OtherConfigurationSimilarity;
        }

        if (target.StorageGb is not null && listing.StorageGb is null)
        {
            similarity *= 0.7;
        }

        return similarity;
    }
}
