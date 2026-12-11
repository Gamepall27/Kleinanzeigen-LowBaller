using LowBaller.Application.Abstractions;
using LowBaller.Domain.Listings;
using LowBaller.Domain.Products;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LowBaller.Application.Identification;

public interface IProductIdentificationService
{
    Task<ProductIdentification> IdentifyAsync(ListingSnapshot listing, CancellationToken cancellationToken);
}

/// <summary>
/// Hybrid product identification: normalisation, catalog alias matching (exact and fuzzy),
/// model-number detection, structured attributes and – only if needed – an optional AI extractor.
/// </summary>
public sealed class ProductIdentificationService : IProductIdentificationService
{
    private static readonly HashSet<string> VariantModifiers =
    [
        "pro", "max", "plus", "mini", "ultra", "lite", "fe", "oled", "slim", "digital",
    ];

    private static readonly HashSet<string> GraphicsCardModifiers = ["ti", "super", "xt", "xtx"];

    private readonly IProductCatalog _catalog;
    private readonly IProductExtractionAiProvider? _aiProvider;
    private readonly IdentificationOptions _options;
    private readonly ILogger<ProductIdentificationService> _logger;
    private readonly IReadOnlyList<(CatalogProduct Product, string[] Tokens)> _aliases;
    private readonly IReadOnlyList<(CatalogProduct Product, string[] Tokens)> _modelNumbers;

    public ProductIdentificationService(
        IProductCatalog catalog,
        IOptions<IdentificationOptions> options,
        ILogger<ProductIdentificationService> logger,
        IProductExtractionAiProvider? aiProvider = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(options);
        _catalog = catalog;
        _aiProvider = aiProvider;
        _options = options.Value;
        _logger = logger;

        _aliases = catalog.Products
            .SelectMany(product => product.Aliases.Append(product.Model).Select(alias => (product, TextNormalizer.Tokenize(alias))))
            .Where(entry => entry.Item2.Length > 0)
            .DistinctBy(entry => (entry.product.Id, string.Join(' ', entry.Item2)))
            .ToArray();

        _modelNumbers = catalog.Products
            .SelectMany(product => product.ModelNumbers.Select(number => (product, TextNormalizer.Tokenize(number))))
            .Where(entry => entry.Item2.Length > 0)
            .ToArray();
    }

    public async Task<ProductIdentification> IdentifyAsync(ListingSnapshot listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var titleTokens = TextNormalizer.Tokenize(listing.Title);
        var descriptionTokens = TextNormalizer.Tokenize(listing.Description);
        var allTokens = titleTokens.Concat(descriptionTokens).ToArray();

        // Feature detection keeps sentence boundaries so that "nicht defekt. Sehr guter Zustand" is read correctly.
        var featureTokens = TextNormalizer.TokenizeWithBoundaries(listing.Title)
            .Append(TextNormalizer.Boundary)
            .Concat(TextNormalizer.TokenizeWithBoundaries(listing.Description))
            .ToArray();
        var notes = new List<string>();

        var titleMatches = FindMatches(titleTokens);
        var best = SelectBest(titleMatches);
        var confidenceFactor = 1.0;
        var method = IdentificationMethod.CatalogExact;

        var modelAttribute = GetAttribute(listing, "Modell");
        var attributeMatch = modelAttribute is null ? null : SelectBest(FindMatches(TextNormalizer.Tokenize(modelAttribute)));

        if (best is null && attributeMatch is not null)
        {
            best = attributeMatch;
            method = IdentificationMethod.StructuredAttributes;
            confidenceFactor *= 0.9;
            notes.Add("Modell aus den strukturierten Anzeigendetails übernommen.");
        }
        else if (best is not null && attributeMatch is not null && attributeMatch.Product.Id != best.Product.Id)
        {
            confidenceFactor *= 0.8;
            notes.Add($"Widerspruch: Titel nennt \"{best.Product.Model}\", Anzeigendetails nennen \"{attributeMatch.Product.Model}\". Titel wurde bevorzugt.");
        }

        if (best is null)
        {
            var descriptionMatch = SelectBest(FindMatches(descriptionTokens.Take(80).ToArray()));
            if (descriptionMatch is not null)
            {
                best = descriptionMatch;
                confidenceFactor *= 0.75;
                notes.Add("Produkt nur in der Beschreibung erkannt, nicht im Titel.");
            }
        }

        // Model numbers are the strongest signal and can override alias matches.
        var modelNumberMatch = _modelNumbers.FirstOrDefault(entry => TokenPhrases.FindAll(allTokens, entry.Tokens).Any());
        string? modelNumber = null;
        if (modelNumberMatch.Product is not null)
        {
            modelNumber = modelNumberMatch.Product.ModelNumbers.First(number =>
                TextNormalizer.Tokenize(number).SequenceEqual(modelNumberMatch.Tokens));
            if (best is null || best.Product.Id == modelNumberMatch.Product.Id)
            {
                // Keep the title span of an alias match so overlap and variant checks still work.
                best = best is null ? new AliasMatch(modelNumberMatch.Product, 1, 0, 0, 0) : best with { Score = 1 };
                confidenceFactor = Math.Max(confidenceFactor, 1.05);
            }
            else
            {
                notes.Add($"Modellnummer {modelNumber} passt nicht zum Titel.");
                confidenceFactor *= 0.85;
            }
        }

        if (best is null)
        {
            var aiResult = await TryAiExtractionAsync(listing, cancellationToken).ConfigureAwait(false);
            if (aiResult is not null)
            {
                return aiResult;
            }

            notes.Add("Kein Produkt aus dem unterstützten Katalog erkannt.");
            return ProductIdentification.Unidentified(notes) with
            {
                IsAccessoryOnly = ListingFeatureExtractor.IsAccessoryOnly(titleTokens, 0),
            };
        }

        if (best.Score < 1)
        {
            method = IdentificationMethod.CatalogFuzzy;
            notes.Add("Produktname wurde mit Tippfehler-Toleranz erkannt.");
        }

        var product = best.Product;
        var confidence = 0.9 * best.Score * confidenceFactor;

        // "iPhone 15 Pro Max" must not silently become "iPhone 15 Pro" if the catalog lacks the variant.
        if (best.End > 0 && best.End < titleTokens.Length && IsVariantModifier(product, titleTokens[best.End]))
        {
            var aliasHasModifier = TextNormalizer.Tokenize(product.Model).Contains(titleTokens[best.End]);
            if (!aliasHasModifier)
            {
                confidence *= 0.5;
                notes.Add($"Variante unklar: \"{titleTokens[best.End]}\" folgt auf den erkannten Modellnamen.");
            }
        }

        var distinctProducts = titleMatches
            .Where(match => match.Score >= _options.MinFuzzyScore)
            .Where(match => best.End > 0 && (match.End <= best.Start || match.Start >= best.End))
            .Select(match => match.Product.Id)
            .Where(id => id != product.Id)
            .Distinct()
            .ToArray();
        var hasMultipleProducts = distinctProducts.Length > 0 && !titleTokens.Contains("oder");
        if (hasMultipleProducts)
        {
            confidence *= 0.5;
            notes.Add("Die Anzeige scheint mehrere Produkte zu enthalten.");
        }

        var storage = ResolveStorage(product, titleTokens, descriptionTokens, GetAttribute(listing, "Speicher"), notes, ref confidence);

        var defects = ListingFeatureExtractor.DetectDefects(featureTokens);
        var conditionAttribute = listing.Condition ?? GetAttribute(listing, "Zustand");
        var condition = ListingFeatureExtractor.DetectCondition(conditionAttribute, featureTokens, defects.Count > 0);
        if (condition == ItemCondition.Defective && defects.Count == 0)
        {
            defects = ["Als defekt angegeben"];
        }

        var colorFromTitle = ListingFeatureExtractor.DetectColor(titleTokens);
        var color = colorFromTitle ?? ListingFeatureExtractor.DetectColor(TextNormalizer.Tokenize(GetAttribute(listing, "Farbe")))
            ?? ListingFeatureExtractor.DetectColor(descriptionTokens);

        var ruleBased = new ProductIdentification
        {
            IsIdentified = true,
            CatalogId = product.Id,
            Category = product.Category,
            Manufacturer = product.Manufacturer,
            ProductFamily = product.Family,
            Model = product.Model,
            ModelNumber = modelNumber,
            Generation = product.Generation,
            StorageGb = storage,
            Color = color,
            BatteryHealthPercent = SupportsBattery(product.Category)
                ? ListingFeatureExtractor.DetectBatteryHealth($"{listing.Title}\n{listing.Description}")
                : null,
            Condition = condition,
            OriginalPackaging = ListingFeatureExtractor.DetectOriginalPackaging(featureTokens),
            HasWarranty = ListingFeatureExtractor.DetectWarranty(featureTokens),
            HasInvoice = ListingFeatureExtractor.DetectInvoice(featureTokens),
            Accessories = ListingFeatureExtractor.DetectAccessories(featureTokens),
            Defects = defects,
            IsAccessoryOnly = ListingFeatureExtractor.IsAccessoryOnly(titleTokens, best.End),
            HasMultipleProducts = hasMultipleProducts,
            Confidence = Math.Round(Math.Clamp(confidence, 0, 1), 3),
            Method = method,
            Notes = notes,
        };

        if (ruleBased.Confidence >= _options.AiFallbackThreshold)
        {
            return ruleBased;
        }

        var aiIdentification = await TryAiExtractionAsync(listing, cancellationToken).ConfigureAwait(false);
        return aiIdentification is not null && aiIdentification.Confidence > ruleBased.Confidence
            ? aiIdentification with
            {
                Defects = ruleBased.Defects,
                Accessories = ruleBased.Accessories,
                OriginalPackaging = ruleBased.OriginalPackaging,
                BatteryHealthPercent = ruleBased.BatteryHealthPercent,
                IsAccessoryOnly = ruleBased.IsAccessoryOnly,
            }
            : ruleBased;
    }

    private static bool IsVariantModifier(CatalogProduct product, string token) =>
        VariantModifiers.Contains(token) || (product.Category == ProductCategory.GraphicsCard && GraphicsCardModifiers.Contains(token));

    private static bool SupportsBattery(ProductCategory category) =>
        category is ProductCategory.Smartphone or ProductCategory.Tablet or ProductCategory.Smartwatch or ProductCategory.Laptop;

    private static string? GetAttribute(ListingSnapshot listing, string keyPrefix) =>
        listing.Attributes
            .Where(pair => pair.Key.StartsWith(keyPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static int? ResolveStorage(
        CatalogProduct product,
        string[] titleTokens,
        string[] descriptionTokens,
        string? storageAttribute,
        List<string> notes,
        ref double confidence)
    {
        if (product.StorageOptionsGb.Count == 0)
        {
            return null;
        }

        var candidates = ListingFeatureExtractor.DetectStorageValues(titleTokens)
            .Concat(ListingFeatureExtractor.DetectStorageValues(TextNormalizer.Tokenize(storageAttribute)))
            .Concat(ListingFeatureExtractor.DetectStorageValues(descriptionTokens))
            .ToArray();

        foreach (var candidate in candidates)
        {
            if (product.StorageOptionsGb.Contains(candidate))
            {
                return candidate;
            }
        }

        if (product.StorageOptionsGb.Count == 1)
        {
            return product.StorageOptionsGb[0];
        }

        confidence *= 0.85;
        var baseStorage = product.BaseStorageGb!.Value;
        notes.Add(candidates.Length > 0
            ? $"Angegebene Speichergröße passt zu keiner bekannten Variante – Basisvariante ({baseStorage} GB) angenommen."
            : $"Speichergröße nicht erkannt – Basisvariante ({baseStorage} GB) angenommen.");
        return baseStorage;
    }

    private List<AliasMatch> FindMatches(string[] tokens)
    {
        var matches = new List<AliasMatch>();
        if (tokens.Length == 0)
        {
            return matches;
        }

        foreach (var (product, aliasTokens) in _aliases)
        {
            for (var start = 0; start <= tokens.Length - aliasTokens.Length; start++)
            {
                var score = 1.0;
                for (var k = 0; k < aliasTokens.Length && score > 0; k++)
                {
                    score *= FuzzyMatcher.TokenSimilarity(aliasTokens[k], tokens[start + k]);
                }

                if (score >= _options.MinFuzzyScore)
                {
                    matches.Add(new AliasMatch(product, score, aliasTokens.Length, start, start + aliasTokens.Length));
                }
            }
        }

        return matches;
    }

    private static AliasMatch? SelectBest(IEnumerable<AliasMatch> matches) =>
        matches
            .OrderByDescending(match => match.Length)
            .ThenByDescending(match => match.Score)
            .ThenBy(match => match.Start)
            .FirstOrDefault();

    private async Task<ProductIdentification?> TryAiExtractionAsync(ListingSnapshot listing, CancellationToken cancellationToken)
    {
        if (_aiProvider is not { IsEnabled: true })
        {
            return null;
        }

        try
        {
            var untrusted = new UntrustedListingText(listing.Title, listing.Description, listing.Attributes);
            var result = await _aiProvider.ExtractAsync(untrusted, _catalog.Products, cancellationToken).ConfigureAwait(false);

            // The model may only choose from the catalog. Anything else is discarded.
            var product = result?.CatalogId is null ? null : _catalog.FindById(result.CatalogId);
            if (product is null || result is null)
            {
                return null;
            }

            var storage = result.StorageGb is { } gb && product.StorageOptionsGb.Contains(gb) ? gb : product.BaseStorageGb;
            return new ProductIdentification
            {
                IsIdentified = true,
                CatalogId = product.Id,
                Category = product.Category,
                Manufacturer = product.Manufacturer,
                ProductFamily = product.Family,
                Model = product.Model,
                Generation = product.Generation,
                StorageGb = storage,
                Condition = result.Condition,
                Confidence = Math.Clamp(result.Confidence, 0, _options.MaxAiConfidence),
                Method = IdentificationMethod.Llm,
                Notes = [$"Produkt per KI ({_aiProvider.Name}) erkannt und gegen den Katalog validiert."],
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "AI extraction failed with provider {Provider}", _aiProvider.Name);
            return null;
        }
    }

    private sealed record AliasMatch(CatalogProduct Product, double Score, int Length, int Start, int End);
}
