using System.Globalization;
using LowBaller.Application.Identification;
using LowBaller.Application.MarketData;
using LowBaller.Application.Pricing;
using LowBaller.Application.Valuation;
using LowBaller.Domain.Listings;
using LowBaller.Domain.MarketData;
using LowBaller.Domain.Products;
using LowBaller.Domain.Valuation;
using Microsoft.Extensions.Options;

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
    TimeProvider timeProvider,
    IOptions<IdentificationOptions>? identificationOptions = null) : IListingAnalysisService
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private readonly IdentificationOptions _identificationOptions = identificationOptions?.Value ?? new IdentificationOptions();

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

        // Not in the catalog and no AI: search by the cleaned-up title, if a text-based source is available.
        // Accessories sold on their own (controller, charging station ...) are products of their own, too.
        if (!product.IsIdentified && product.SearchQuery is not null && marketDataService.SupportsDynamicProducts)
        {
            product = PromoteToFreeTextProduct(product);
        }

        // An accessory can only be valued by text search; it must never be valued with a catalog device's prices.
        if (product.IsAccessoryOnly && !product.IsDynamicProduct)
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

        if (product.IsDynamicProduct && !marketDataService.SupportsDynamicProducts)
        {
            return new ListingAnalysis
            {
                ListingId = listing.ListingId,
                Status = AnalysisStatus.NotIdentified,
                StatusReason = "Produkt nicht im Katalog – für beliebige Produkte ist eine echte Datenquelle (eBay-API oder KI-Websuche) nötig",
                AskingPrice = listing.Price,
                Product = product,
                IsSimulated = false,
                IsAiAssisted = product.Method == IdentificationMethod.Llm,
                AnalyzedAt = now,
            };
        }

        if (!product.IsIdentified || product.CatalogId is null || product.VariantKey is null)
        {
            return new ListingAnalysis
            {
                ListingId = listing.ListingId,
                Status = AnalysisStatus.NotIdentified,
                StatusReason = marketDataService.SupportsDynamicProducts
                    ? "Produkt konnte nicht erkannt werden"
                    : "Produkt nicht im unterstützten Katalog erkannt",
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
            SearchQuery = product.SearchQuery ?? ProductIdentificationService.ComposeSearchQuery(product.Manufacturer, product.Model),
            IsDynamicProduct = product.IsDynamicProduct,
            IsAccessory = product.IsAccessoryOnly,
        };

        var marketData = await GetComparablesAsync(product, query, cancellationToken).ConfigureAwait(false);
        var valuation = valuationService.Valuate(product, marketData.Listings, marketData.DataSources);
        var isAiAssisted = product.Method == IdentificationMethod.Llm || marketData.Listings.Any(comparable => comparable.IsAiCollected);
        valuation = valuation with { IsAiAssisted = isAiAssisted };
        if (marketData.Warnings.Count > 0)
        {
            valuation = valuation with { ValuationWarnings = [.. marketData.Warnings, .. valuation.ValuationWarnings] };
        }

        IReadOnlyList<BundleItemValuation> bundle = [];
        if (product.BundleComponents.Count > 0 && valuation.Status == ValuationStatus.Estimated)
        {
            (valuation, bundle) = await ValuateBundleAsync(product, valuation, cancellationToken).ConfigureAwait(false);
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
            Explanation = BuildExplanation(product, valuation, askingPrice, deviation, bundle),
            DepreciatingFactors = BuildDepreciatingFactors(product),
            Bundle = bundle,
            IsSimulated = valuation.IsSimulated,
            IsAiAssisted = isAiAssisted,
            AnalyzedAt = now,
        };
    }

    /// <summary>
    /// Computers are searched twice: by brand and model line (other configurations of the same model) and by their
    /// components across brands ("Laptop RTX 3050 i5"). Both result sets are weighed by component strength later.
    /// </summary>
    private async Task<AggregatedMarketData> GetComparablesAsync(ProductIdentification product, MarketDataQuery query, CancellationToken cancellationToken)
    {
        if (product.Specs is null || !product.IsDynamicProduct)
        {
            return await marketDataService.GetComparablesAsync(query, cancellationToken).ConfigureAwait(false);
        }

        var specQuery = DeviceSpecExtractor.SpecSearchQuery(product.Specs, product.Category == ProductCategory.Laptop);
        MarketDataQuery[] queries = string.Equals(specQuery, query.SearchQuery, StringComparison.OrdinalIgnoreCase)
            ? [query]
            : [query, query with { SearchQuery = specQuery, VariantKey = $"{query.VariantKey}:specs:{specQuery}" }];
        var results = await Task.WhenAll(queries.Select(q => marketDataService.GetComparablesAsync(q, cancellationToken))).ConfigureAwait(false);

        return results.Length == 1 ? results[0] : results[0] with
        {
            Listings = [.. results.SelectMany(result => result.Listings)],
            DataSources = [.. results.SelectMany(result => result.DataSources).Distinct(StringComparer.Ordinal)],
            Warnings = [.. results.SelectMany(result => result.Warnings).Distinct(StringComparer.Ordinal)],
            IsSimulated = results.Any(result => result.IsSimulated),
        };
    }

    /// <summary>Further parts of one offer that are valued with a search of their own.</summary>
    private const int MaxValuedBundleComponents = 8;

    /// <summary>
    /// Values every further part of a combination offer on its own and adds the values to the main product's.
    /// Parts that cannot be valued (vague "Spiele", no data) are listed with a reason and lower the confidence,
    /// because the bundle value is then too low rather than too high.
    /// </summary>
    private async Task<(ValuationResult Valuation, IReadOnlyList<BundleItemValuation> Items)> ValuateBundleAsync(
        ProductIdentification product,
        ValuationResult mainValuation,
        CancellationToken cancellationToken)
    {
        var mainName = product.Edition is null ? product.Model ?? "Hauptprodukt" : $"{product.Model} {product.Edition}";
        var items = new List<BundleItemValuation>
        {
            new()
            {
                Name = mainName,
                Kind = "Main",
                SearchQuery = product.SearchQuery,
                UnitValue = mainValuation.EstimatedMarketValue,
                TotalValue = mainValuation.EstimatedMarketValue,
                LowerValue = mainValuation.LowerMarketValue,
                UpperValue = mainValuation.UpperMarketValue,
                ConfidenceScore = mainValuation.ConfidenceScore,
                SampleSize = mainValuation.SampleSize,
                Note = product.Edition is null ? null : "Sonderedition: bewertet wie das Standardmodell",
            },
        };

        var parts = await Task.WhenAll(product.BundleComponents.Take(MaxValuedBundleComponents)
            .Select(component => ValuateBundleComponentAsync(product, component, cancellationToken))).ConfigureAwait(false);
        items.AddRange(parts.Select(part => part.Item));

        // Every part costs a search. Parts beyond the limit are listed without a value, so the total is not taken as complete.
        items.AddRange(product.BundleComponents.Skip(MaxValuedBundleComponents).Select(component => new BundleItemValuation
        {
            Name = component.Name,
            Quantity = component.Quantity,
            Kind = component.Kind.ToString(),
            SearchQuery = component.SearchQuery,
            Note = $"Nicht bewertet: höchstens {MaxValuedBundleComponents} weitere Teile pro Anzeige",
        }));

        var valued = items.Where(item => item.TotalValue is not null).ToList();
        var total = valued.Sum(item => item.TotalValue!.Value);
        var lower = valued.Sum(item => (item.LowerValue ?? item.UnitValue!.Value) * item.Quantity);
        var upper = valued.Sum(item => (item.UpperValue ?? item.UnitValue!.Value) * item.Quantity);

        // Value-weighted confidence of the valued parts, lowered for every part without a value.
        var weightedConfidence = total > 0
            ? valued.Sum(item => (double)item.TotalValue!.Value * (item.ConfidenceScore ?? 0)) / (double)total
            : mainValuation.ConfidenceScore;
        var unvalued = items.Count - valued.Count;
        var bundleFactor = Math.Max(0.5, 0.95 * Math.Pow(0.85, unvalued));
        var confidence = (int)Math.Round(Math.Clamp(weightedConfidence * bundleFactor, 0, 100));

        var warnings = new List<string> { "Kombi-Angebot: Der Marktwert ist die Summe der einzeln bewerteten Bestandteile." };
        if (unvalued > 0)
        {
            var names = string.Join(", ", items.Where(item => item.TotalValue is null).Select(item => item.Name));
            warnings.Add($"Nicht bewertet: {names}. Der tatsächliche Wert des Angebots liegt eher höher.");
        }

        var valuation = mainValuation with
        {
            EstimatedMarketValue = Math.Round(total, 0),
            LowerMarketValue = Math.Round(lower, 0),
            UpperMarketValue = Math.Round(upper, 0),
            ConfidenceScore = confidence,
            ValuationMethod = "Kombi-Angebot: Summe der Einzelwerte",
            ValuationWarnings = [.. warnings, .. mainValuation.ValuationWarnings],
            IsSimulated = mainValuation.IsSimulated || parts.Any(part => part.IsSimulated),
            DataSources = [.. mainValuation.DataSources.Concat(parts.SelectMany(part => part.DataSources)).Distinct()],
            ConfidenceBreakdown =
            [
                .. mainValuation.ConfidenceBreakdown,
                new ConfidenceComponent("Kombi-Angebot (bewertete Bestandteile)", bundleFactor, 0),
            ],
        };
        return (valuation, items);
    }

    private async Task<(BundleItemValuation Item, bool IsSimulated, IReadOnlyList<string> DataSources)> ValuateBundleComponentAsync(
        ProductIdentification main,
        BundleComponent component,
        CancellationToken cancellationToken)
    {
        var item = new BundleItemValuation
        {
            Name = component.Name,
            Quantity = component.Quantity,
            Kind = component.Kind.ToString(),
            SearchQuery = component.SearchQuery,
        };
        if (!component.CanBeValued)
        {
            return (item with { Note = "Zu unbestimmt für eine Bewertung" }, false, []);
        }

        if (!marketDataService.SupportsDynamicProducts)
        {
            return (item with { Note = "Keine Datenquelle für die Suche per Suchbegriff" }, false, []);
        }

        var slug = string.Join('-', TextNormalizer.Tokenize(component.SearchQuery));
        var target = new ProductIdentification
        {
            IsIdentified = true,
            CatalogId = ProductIdentification.DynamicIdPrefix + slug,
            Model = component.SearchQuery,
            SearchQuery = component.SearchQuery,
            Condition = main.Condition,
            Confidence = _identificationOptions.FreeTextConfidence,
            Method = IdentificationMethod.FreeText,
            IsAccessoryOnly = component.Kind == BundleComponentKind.Accessory,
        };
        var query = new MarketDataQuery
        {
            CatalogId = target.CatalogId,
            VariantKey = target.VariantKey ?? target.CatalogId,
            Category = ProductCategory.Unknown,
            Manufacturer = string.Empty,
            Model = component.SearchQuery!,
            SearchQuery = component.SearchQuery!,
            IsDynamicProduct = true,
            IsAccessory = target.IsAccessoryOnly,
        };

        var marketData = await marketDataService.GetComparablesAsync(query, cancellationToken).ConfigureAwait(false);
        var valuation = valuationService.Valuate(target, marketData.Listings, marketData.DataSources);
        if (valuation.Status != ValuationStatus.Estimated || valuation.EstimatedMarketValue is not { } unit)
        {
            return (item with { SampleSize = valuation.SampleSize, Note = "Zu wenige Vergleichspreise" }, valuation.IsSimulated, marketData.DataSources);
        }

        return (item with
        {
            UnitValue = unit,
            TotalValue = unit * component.Quantity,
            LowerValue = valuation.LowerMarketValue,
            UpperValue = valuation.UpperMarketValue,
            ConfidenceScore = valuation.ConfidenceScore,
            SampleSize = valuation.SampleSize,
        }, valuation.IsSimulated, marketData.DataSources);
    }

    private ProductIdentification PromoteToFreeTextProduct(ProductIdentification product)
    {
        var slug = string.Join('-', TextNormalizer.Tokenize(product.SearchQuery));
        return product with
        {
            IsIdentified = true,
            CatalogId = ProductIdentification.DynamicIdPrefix + slug,
            Model = product.SearchQuery,
            Confidence = _identificationOptions.FreeTextConfidence,
            Method = IdentificationMethod.FreeText,
            Notes = [.. product.Notes, $"Kein Katalogprodukt: Vergleichspreise werden per Suchbegriff \"{product.SearchQuery}\" gesucht."],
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

    private static string DescribeSpecs(DeviceSpecs specs)
    {
        var parts = new List<string>();
        if (specs.Cpu is not null) parts.Add(specs.Cpu);
        if (specs.Gpu is not null) parts.Add(specs.Gpu);
        if (specs.RamGb is not null) parts.Add($"{specs.RamGb} GB RAM");
        if (specs.StorageGb is { } storage) parts.Add($"{FormatStorage(storage)} Speicher");
        if (specs.DisplayInches is { } inches) parts.Add(string.Create(German, $"{inches:0.#} Zoll"));
        return string.Join(", ", parts);
    }

    private static List<string> BuildExplanation(
        ProductIdentification product,
        ValuationResult valuation,
        decimal? askingPrice,
        double? deviation,
        IReadOnlyList<BundleItemValuation> bundle)
    {
        var lines = new List<string>();
        var variant = product.StorageGb is { } storage ? $"{product.Model} ({FormatStorage(storage)})" : product.Model;
        if (product.Specs is { } specs)
        {
            variant = $"{(product.Manufacturer is null ? string.Empty : product.Manufacturer + " ")}{product.Model} mit {DescribeSpecs(specs)}";
        }

        lines.Add($"Erkannt als {variant} – Erkennungssicherheit {product.Confidence * 100:0} %.");
        if (bundle.Count > 0)
        {
            var parts = bundle.Select(item => item.TotalValue is { } total
                ? string.Create(German, $"{(item.Quantity > 1 ? $"{item.Quantity}× " : string.Empty)}{item.Name} {total:0} €")
                : $"{item.Name} (nicht bewertet)");
            lines.Add(string.Create(German, $"Kombi-Angebot: {string.Join(" + ", parts)} = {valuation.EstimatedMarketValue:0} €."));
        }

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
        if (product.Specs is not null)
        {
            var used = valuation.ComparableListings.Where(c => c.ExclusionReason is null && !c.IsOutlier).ToList();
            int Count(string match) => used.Count(c => c.Match == match);
            lines.Add(string.Create(German,
                $"Vergleich über die Komponenten: {Count(DeviceComparison.SameModelSameConfiguration)}× gleiches Modell und gleiche Konfiguration, {Count(DeviceComparison.SameModelOtherConfiguration)}× gleiches Modell mit anderer Konfiguration, {Count(DeviceComparison.OtherModelSimilarConfiguration)}× andere Modelle und Marken mit ähnlich starken Komponenten. Preise stärkerer oder schwächerer Geräte sind auf die Leistung dieses Geräts umgerechnet, gleiche Modelle zählen mehr."));
        }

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

        if (product.Method == IdentificationMethod.Llm)
        {
            lines.Add("Das Produkt wurde per KI erkannt. Bitte prüfen, ob Modell und Variante stimmen.");
        }
        else if (product.Method == IdentificationMethod.FreeText)
        {
            lines.Add($"Kein Katalogprodukt: Vergleich über den Suchbegriff \"{product.SearchQuery}\". Das Ergebnis ist entsprechend grob.");
        }

        if (valuation.ComparableListings.Any(c => c.Listing.IsAiCollected && c.ExclusionReason is null))
        {
            lines.Add("Ein Teil der Vergleichspreise wurde per KI-Websuche gesammelt. Jede Quelle ist verlinkt – Preise bitte stichprobenartig prüfen.");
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
