using System.Globalization;
using LowBaller.Application.Identification;
using LowBaller.Application.MarketData;
using LowBaller.Application.Pricing;
using LowBaller.Application.Valuation;
using LowBaller.Domain.Listings;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Domain.Valuation;

namespace LowBaller.Application.Analysis;

public interface IListingAnalysisService
{
    Task<ListingAnalysis> AnalyzeAsync(ListingSnapshot listing, CancellationToken cancellationToken);

    Task<IReadOnlyList<ListingAnalysis>> AnalyzeBatchAsync(IReadOnlyList<ListingSnapshot> listings, CancellationToken cancellationToken);
}

/// <summary>
/// Use case: identify the product of a listing, fetch market data for the product variant,
/// estimate the market value and rate the asking price.
/// </summary>
public sealed class ListingAnalysisService(
    IProductIdentificationService identificationService,
    IMarketDataAggregationService marketDataService,
    IMarketValuationService valuationService,
    IPriceRatingClassifier ratingClassifier,
    INegotiationService negotiationService,
    TimeProvider timeProvider) : IListingAnalysisService
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public async Task<IReadOnlyList<ListingAnalysis>> AnalyzeBatchAsync(IReadOnlyList<ListingSnapshot> listings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listings);

        // Market data is cached and de-duplicated per product variant, so parallel analysis is cheap.
        var tasks = listings.Select(listing => AnalyzeAsync(listing, cancellationToken));
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    public async Task<ListingAnalysis> AnalyzeAsync(ListingSnapshot listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);
        var now = timeProvider.GetUtcNow();
        var titleTokens = TextNormalizer.Tokenize(listing.Title);

        var notApplicableReason = GetNotApplicableReason(listing, titleTokens);
        if (notApplicableReason is not null)
        {
            return new ListingAnalysis
            {
                ListingId = listing.ListingId,
                Status = AnalysisStatus.NotApplicable,
                StatusReason = notApplicableReason,
                AskingPrice = listing.Price,
                Product = ProductIdentification.Unidentified([]),
                IsSimulated = false,
                AnalyzedAt = now,
            };
        }

        var product = await identificationService.IdentifyAsync(listing, cancellationToken).ConfigureAwait(false);

        if (product.IsAccessoryOnly)
        {
            return new ListingAnalysis
            {
                ListingId = listing.ListingId,
                Status = AnalysisStatus.NotApplicable,
                StatusReason = "Zubehör oder Ersatzteil statt Hauptprodukt",
                AskingPrice = listing.Price,
                Product = product,
                IsSimulated = false,
                AnalyzedAt = now,
            };
        }

        if (!product.IsIdentified || product.CatalogId is null || product.VariantKey is null)
        {
            return new ListingAnalysis
            {
                ListingId = listing.ListingId,
                Status = AnalysisStatus.NotIdentified,
                StatusReason = "Produkt nicht im unterstützten Katalog erkannt",
                AskingPrice = listing.Price,
                Product = product,
                IsSimulated = false,
                AnalyzedAt = now,
            };
        }

        var query = new MarketDataQuery
        {
            CatalogId = product.CatalogId,
            VariantKey = product.VariantKey,
            Category = product.Category,
            Manufacturer = product.Manufacturer ?? string.Empty,
            Model = product.Model ?? string.Empty,
            StorageGb = product.StorageGb,
        };

        var marketData = await marketDataService.GetComparablesAsync(query, cancellationToken).ConfigureAwait(false);
        var valuation = valuationService.Valuate(product, marketData.Listings, marketData.DataSources);
        if (marketData.Warnings.Count > 0)
        {
            valuation = valuation with { ValuationWarnings = [.. marketData.Warnings, .. valuation.ValuationWarnings] };
        }

        var askingPrice = listing.PriceKind is ListingPriceKind.GiveAway or ListingPriceKind.OnRequest ? null : listing.Price;
        var deviation = ratingClassifier.ComputeDeviationPercent(askingPrice, valuation.EstimatedMarketValue);
        var rating = ratingClassifier.Classify(askingPrice, valuation);
        var negotiation = negotiationService.Recommend(askingPrice, valuation);

        return new ListingAnalysis
        {
            ListingId = listing.ListingId,
            Status = valuation.Status == ValuationStatus.Estimated ? AnalysisStatus.Analyzed : AnalysisStatus.InsufficientData,
            StatusReason = valuation.Status == ValuationStatus.Estimated ? null : "Unzureichende Datengrundlage",
            AskingPrice = askingPrice,
            Product = product,
            Valuation = valuation,
            PriceDeviationPercent = deviation,
            Rating = rating,
            Negotiation = negotiation,
            Explanation = BuildExplanation(product, valuation, askingPrice, deviation),
            DepreciatingFactors = BuildDepreciatingFactors(product),
            IsSimulated = valuation.IsSimulated,
            AnalyzedAt = now,
        };
    }

    private static string? GetNotApplicableReason(ListingSnapshot listing, string[] titleTokens)
    {
        if (listing.IsWantedAd || ListingFeatureExtractor.IsWantedAd(titleTokens))
        {
            return "Gesuch – kein Verkaufsangebot";
        }

        if (listing.PriceKind == ListingPriceKind.GiveAway)
        {
            return "Zu verschenken";
        }

        if (ListingFeatureExtractor.IsServiceOffer(titleTokens))
        {
            return "Dienstleistung oder Ankauf statt Produktangebot";
        }

        return null;
    }

    private static List<string> BuildExplanation(ProductIdentification product, ValuationResult valuation, decimal? askingPrice, double? deviation)
    {
        var lines = new List<string>();
        var variant = product.StorageGb is { } storage ? $"{product.Model} ({FormatStorage(storage)})" : product.Model;
        lines.Add($"Erkannt als {variant} – Erkennungssicherheit {product.Confidence * 100:0} %.");

        if (valuation.Status != ValuationStatus.Estimated)
        {
            lines.Add($"Nur {valuation.SampleSize} verwertbare Vergleichspreise – auf eine Schätzung wird bewusst verzichtet.");
            return lines;
        }

        var excluded = valuation.ComparableListings.Count(c => c.ExclusionReason is not null && !c.IsOutlier);
        var outliers = valuation.Statistics?.OutliersRemoved ?? 0;
        lines.Add(string.Create(German,
            $"Grundlage: {valuation.SampleSize} Vergleichspreise ({valuation.SoldSampleSize} Verkaufspreise, {valuation.ActiveListingSampleSize} Angebotspreise), {excluded} unpassende Angebote ausgeschlossen, {outliers} Ausreißer entfernt."));
        lines.Add("Verkaufspreise werden stärker gewichtet als Angebotspreise, neuere Daten stärker als ältere.");

        if (product.Condition != ItemCondition.Unknown)
        {
            lines.Add($"Zustand \"{DescribeCondition(product.Condition)}\" ist im Marktwert berücksichtigt.");
        }

        if (askingPrice is not null && deviation is not null)
        {
            var direction = deviation >= 0 ? "über" : "unter";
            lines.Add(string.Create(German,
                $"Der Angebotspreis von {askingPrice:0} € liegt {Math.Abs(deviation.Value):0.0} % {direction} dem geschätzten Marktwert von {valuation.EstimatedMarketValue:0} €."));
        }

        if (valuation.IsSimulated)
        {
            lines.Add("Achtung: Die Vergleichspreise sind simuliert (Entwicklungsmodus) und keine echten Marktdaten.");
        }

        return lines;
    }

    private static List<string> BuildDepreciatingFactors(ProductIdentification product)
    {
        var factors = new List<string>();
        factors.AddRange(product.Defects.Select(defect => $"Defekt: {defect}"));

        if (product.Condition is ItemCondition.Good or ItemCondition.Acceptable)
        {
            factors.Add($"Zustand: {DescribeCondition(product.Condition)}");
        }

        if (product.BatteryHealthPercent is < 85 and { } battery)
        {
            factors.Add($"Akkukapazität {battery} %");
        }

        if (product.OriginalPackaging == false)
        {
            factors.Add("Ohne Originalverpackung");
        }

        if (product.HasMultipleProducts)
        {
            factors.Add("Mehrere Produkte in einer Anzeige");
        }

        return factors;
    }

    private static string FormatStorage(int gb) => gb >= 1024 && gb % 1024 == 0 ? $"{gb / 1024} TB" : $"{gb} GB";

    public static string DescribeCondition(ItemCondition condition) => condition switch
    {
        ItemCondition.New => "Neu",
        ItemCondition.LikeNew => "Wie neu",
        ItemCondition.VeryGood => "Sehr gut",
        ItemCondition.Good => "Gut",
        ItemCondition.Acceptable => "In Ordnung",
        ItemCondition.Defective => "Defekt",
        _ => "Unbekannt",
    };
}
