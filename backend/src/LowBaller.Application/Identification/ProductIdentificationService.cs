using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LowBaller.Application.Abstractions;
using LowBaller.Application.Caching;
using LowBaller.Application.Valuation;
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
/// Listings outside the catalog are either described by the AI extractor (dynamic product) or returned unidentified
/// together with a search phrase derived from the title, which text-based market data providers can use.
/// </summary>
public sealed class ProductIdentificationService : IProductIdentificationService
{
    /// <summary>Confidence of a computer known only by its components (no brand, no model line).</summary>
    internal const double SpecOnlyConfidence = 0.5;

    private static readonly HashSet<string> VariantModifiers =
    [
        "pro", "max", "plus", "mini", "ultra", "lite", "fe", "oled", "slim", "digital",
    ];

    private static readonly HashSet<string> GraphicsCardModifiers = ["ti", "super", "xt", "xtx"];

    private readonly IProductCatalog _catalog;
    private readonly IProductExtractionAiProvider? _aiProvider;
    private readonly ICacheService? _cache;
    private readonly IComponentScoreEstimator? _scoreEstimator;
    private readonly ComponentPerformanceIndex _performanceIndex;
    private readonly IdentificationOptions _options;
    private readonly ILogger<ProductIdentificationService> _logger;
    private readonly IReadOnlyList<(CatalogProduct Product, string[] Tokens)> _aliases;
    private readonly IReadOnlyList<(CatalogProduct Product, string[] Tokens)> _modelNumbers;

    public ProductIdentificationService(
        IProductCatalog catalog,
        IOptions<IdentificationOptions> options,
        ILogger<ProductIdentificationService> logger,
        IProductExtractionAiProvider? aiProvider = null,
        ICacheService? cache = null,
        IComponentScoreEstimator? scoreEstimator = null,
        ComponentPerformanceIndex? performanceIndex = null)
    {
        _scoreEstimator = scoreEstimator;
        _performanceIndex = performanceIndex ?? ComponentPerformanceIndex.Shared;
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(options);
        _catalog = catalog;
        _aiProvider = aiProvider;
        _cache = cache;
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
        var product = await IdentifyProductAsync(listing, cancellationToken).ConfigureAwait(false);
        product = WithDeviceSpecs(product, listing, _performanceIndex);
        return await EstimateMissingScoresAsync(product, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A processor or graphics chip named exactly but missing from Blender Open Data is placed by the AI among
    /// benchmarked reference components. The estimate is cached for all later listings and marked as an estimate.
    /// Family names ("Intel Core i7") are not estimated: their performance spans a decade of chips.
    /// </summary>
    private async Task<ProductIdentification> EstimateMissingScoresAsync(ProductIdentification product, CancellationToken cancellationToken)
    {
        if (product.Specs is not { } specs || _scoreEstimator is not { IsEnabled: true })
        {
            return product;
        }

        var laptop = product.Category == ProductCategory.Laptop;
        var notes = new List<string>();
        foreach (var (kind, name, score) in new[] { (ComponentKind.Processor, specs.Cpu, specs.CpuScore), (ComponentKind.Graphics, specs.Gpu, specs.GpuScore) })
        {
            if (name is null)
            {
                continue;
            }

            if (score is not null)
            {
                // An estimate made for an earlier listing is as uncertain as a new one.
                if (_performanceIndex.FindEstimate(kind, name, laptop) is { } known)
                {
                    notes.Add(EstimateNote(name, known));
                }

                continue;
            }

            if (DeviceSpecExtractor.Exactness(name) < 3)
            {
                continue;
            }

            var cacheKey = $"component-score:v1:{kind}:{ComponentPerformanceIndex.Key(name)}:{(laptop ? "laptop" : "desktop")}";
            ComponentScore? estimate = null;
            try
            {
                estimate = _cache is null ? null : await _cache.GetAsync<ComponentScore>(cacheKey, cancellationToken).ConfigureAwait(false);
                if (estimate is null)
                {
                    estimate = await _scoreEstimator.EstimateAsync(kind, name, laptop, _performanceIndex.References(kind), cancellationToken).ConfigureAwait(false);
                    if (estimate is not null && _cache is not null)
                    {
                        await _cache.SetAsync(cacheKey, estimate, TimeSpan.FromDays(180), cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(exception, "Performance estimate for {Component} failed", name);
            }

            if (estimate is null)
            {
                notes.Add($"Leistung von {name} ist unbekannt (nicht in Blender Open Data); verglichen wird über die übrigen Komponenten.");
                continue;
            }

            _performanceIndex.AddEstimate(kind, name, laptop, estimate);
            notes.Add(EstimateNote(name, estimate));
        }

        return notes.Count == 0 ? product : product with
        {
            Specs = DeviceSpecExtractor.WithScores(specs, laptop, _performanceIndex),
            // An estimated or unknown component makes the comparison less certain, but the device itself is still
            // identified: never below the confidence of a device known only by its components, which is the
            // threshold for a valuation.
            Confidence = Math.Max(
                Math.Min(product.Confidence, SpecOnlyConfidence),
                Math.Round(product.Confidence * (notes.Any(note => note.Contains("geschätzt", StringComparison.Ordinal)) ? 0.9 : 0.85), 2)),
            Notes = [.. product.Notes, .. notes],
        };

        static string EstimateNote(string component, ComponentScore estimate) => string.Create(
            CultureInfo.GetCultureInfo("de-DE"),
            $"Leistung von {component} nicht in Blender Open Data – geschätzt: Index {estimate.Index:0} ({estimate.Source}).");
    }

    /// <summary>
    /// Laptops and PCs outside the catalog are described by brand, model line and configuration (CPU, GPU, RAM,
    /// SSD, display) read from title, description and details; title values win over the description. The device
    /// is then compared with devices of similarly strong components instead of by its title text.
    /// </summary>
    internal static ProductIdentification WithDeviceSpecs(ProductIdentification product, ListingSnapshot listing, ComponentPerformanceIndex? index = null)
    {
        if (product.IsAccessoryOnly || (product.IsIdentified && !product.IsDynamicProduct))
        {
            return product;
        }

        // "MSI Modern i5-12450H + Lenovo Legion i7-12700H RTX 3060": the second computer is a part of its own, its
        // components must not end up in the configuration of the first one.
        var (mainTitle, otherComputers) = BundleDetector.SplitComputers(listing.Title);
        if (otherComputers is not null && !DeviceSpecExtractor.DescribesComputer(mainTitle))
        {
            if (product.Category != ProductCategory.Laptop)
            {
                // "Dyson V11 + MSI Katana i5 RTX 3050": the main product is no computer.
                return product;
            }

            (mainTitle, otherComputers) = (listing.Title, null);
        }

        var title = DeviceSpecExtractor.Describe(mainTitle, index: index);
        var details = DeviceSpecExtractor.Describe($"{listing.Description} {string.Join(' ', listing.Attributes.Values)}", index: index);
        if (otherComputers is not null)
        {
            // The description may repeat the other computer's components.
            var other = DeviceSpecExtractor.Describe(otherComputers, index: index).Specs;
            details = details with
            {
                Specs = details.Specs with
                {
                    Cpu = details.Specs.Cpu == other.Cpu ? null : details.Specs.Cpu,
                    Gpu = details.Specs.Gpu == other.Gpu ? null : details.Specs.Gpu,
                },
            };
        }

        var mergedSpecs = DeviceSpecExtractor.Merge(title.Specs, details.Specs);
        if (!mergedSpecs.HasProcessorOrGraphics)
        {
            return product;
        }

        // A graphics card or processor sold on its own stays that product; a laptop or a device with both is a computer.
        var isComputer = product.Category == ProductCategory.Laptop || title.MentionsLaptop
            || (product.Category == ProductCategory.Unknown && details.MentionsLaptop)
            || (mergedSpecs.Cpu is not null && (mergedSpecs.Gpu is not null || mergedSpecs.RamGb is not null));
        if (!isComputer)
        {
            return product;
        }

        var laptop = title.MentionsLaptop || details.MentionsLaptop || product.Category == ProductCategory.Laptop || mergedSpecs.DisplayInches is not null;
        var specs = DeviceSpecExtractor.WithScores(mergedSpecs, laptop, index);

        var brand = title.Brand ?? details.Brand
            ?? (product.Manufacturer is { Length: > 0 } manufacturer && !DeviceSpecExtractor.LooksLikeSpecList(manufacturer) ? manufacturer : null);
        var line = title.ModelLine ?? details.ModelLine;
        var deviceWord = laptop ? (specs.GpuScore is not null ? "Gaming-Laptop" : "Laptop") : "PC";
        var model = line ?? deviceWord;
        var specQuery = DeviceSpecExtractor.SpecSearchQuery(specs, laptop);
        var searchQuery = line is not null ? ComposeSearchQuery(brand, line) : specQuery;
        var slug = string.Join('-', TextNormalizer.Tokenize(searchQuery));

        return product with
        {
            IsIdentified = true,
            CatalogId = ProductIdentification.DynamicIdPrefix + slug,
            Category = laptop ? ProductCategory.Laptop : product.Category,
            Manufacturer = brand,
            Model = model,
            // Storage stays in the configuration: in a search phrase "500 GB" would hide most comparable devices.
            StorageGb = null,
            SearchQuery = searchQuery,
            Specs = specs,
            Confidence = Math.Max(product.Confidence, line is not null ? 0.7 : brand is not null ? 0.6 : SpecOnlyConfidence),
            Method = product.Method == IdentificationMethod.None ? IdentificationMethod.FreeText : product.Method,
            // "i5 + RTX 3050" are parts of the device, not further products of a combination offer.
            BundleComponents = [.. product.BundleComponents.Where(component => !DeviceSpecExtractor.IsSpecFragment(component.Name))],
            Notes =
            [
                .. product.Notes,
                $"Konfiguration aus Titel und Beschreibung erkannt{(brand is null ? string.Empty : $", Marke {brand}")}{(line is null ? ", Modellreihe unbekannt" : $", Modell {line}")}.",
            ],
        };
    }

    private async Task<ProductIdentification> IdentifyProductAsync(ListingSnapshot listing, CancellationToken cancellationToken)
    {

        var titleTokens = TextNormalizer.Tokenize(listing.Title);
        var descriptionTokens = TextNormalizer.Tokenize(listing.Description);
        var allTokens = titleTokens.Concat(descriptionTokens).ToArray();

        // Feature detection keeps sentence boundaries so that "nicht defekt. Sehr guter Zustand" is read correctly.
        var featureTokens = TextNormalizer.TokenizeWithBoundaries(listing.Title)
            .Append(TextNormalizer.Boundary)
            .Concat(TextNormalizer.TokenizeWithBoundaries(listing.Description))
            .ToArray();
        var notes = new List<string>();
        var features = DetectFeatures(listing, titleTokens, descriptionTokens, featureTokens);

        var titleMatches = FindMatches(titleTokens);
        var best = SelectBest(titleMatches);

        // The main product of a combination offer is the one in its first part. "Dyson V11 + iPhone 13": the iPhone is a
        // further part, although it is the only catalog product.
        var titleSplit = BundleDetector.Split(listing.Title);
        var productIsFurtherPart = false;
        if (best is not null && titleSplit.Components.Count > 0)
        {
            var mainLength = TextNormalizer.Tokenize(titleSplit.MainSegment).Length;
            if (SelectBest(titleMatches.Where(match => match.End <= mainLength)) is { } mainMatch)
            {
                best = mainMatch;
            }
            else if (BundleDetector.DescribePart(titleSplit.MainSegment) is { Kind: BundleComponentKind.Product })
            {
                return await IdentifyOutsideCatalogAsync(listing, features, notes, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // "OVP + iPhone 13", "Controller + PS5": the first part is only an extra of the product.
                productIsFurtherPart = true;
            }
        }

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
            return await IdentifyOutsideCatalogAsync(listing, features, notes, cancellationToken).ConfigureAwait(false);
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
        // "Xbox Series X + PS5": when the title split puts every further product into a part of its own, the offer is
        // valued part by part, so the products do not make the identification of the main product less certain.
        var bundle = BundleDetector.Split(listing.Title, product.Model);
        var isAccessoryOnly = ListingFeatureExtractor.IsAccessoryOnly(titleTokens, best.End);
        if (productIsFurtherPart && MoveProductToMain(bundle, product) is { } reordered)
        {
            // "2 Controller + PS5" sells the device as well; "Hülle + Panzerglas iPhone 13" sells only accessories.
            bundle = reordered;
            isAccessoryOnly = ListingFeatureExtractor.IsAccessoryOnly(TextNormalizer.Tokenize(bundle.MainSegment), 0);
        }

        var hasMultipleProducts = distinctProducts.Length > 0 && !titleTokens.Contains("oder")
            && !IsResolvedByBundle(bundle, product, distinctProducts.Length);
        if (hasMultipleProducts)
        {
            confidence *= 0.5;
            notes.Add("Die Anzeige scheint mehrere Produkte zu enthalten.");
        }

        var storage = ResolveStorage(product, titleTokens, descriptionTokens, GetAttribute(listing, "Speicher"), notes, ref confidence);

        var ruleBased = ApplyFeatures(new ProductIdentification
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
            IsAccessoryOnly = isAccessoryOnly,
            HasMultipleProducts = hasMultipleProducts,
            Confidence = Math.Round(Math.Clamp(confidence, 0, 1), 3),
            Method = method,
            Notes = notes,
            SearchQuery = ComposeSearchQuery(product.Manufacturer, product.Model),
        }, features, listing);

        // "PS5 Controller": the title names a catalog device, but the listing sells an accessory of it.
        // The accessory is valued as a product of its own, never with the device's prices.
        if (ruleBased.IsAccessoryOnly)
        {
            return await IdentifyAccessoryAsync(listing, features, product.Manufacturer, cancellationToken).ConfigureAwait(false);
        }

        // Combination offer ("Xbox Series X + TMX Lenkrad + 2 Controller + Spiele"): the AI, when available,
        // names the further parts more precisely than the title split.
        if (bundle.Components.Count > 0)
        {
            ruleBased = ruleBased with { BundleComponents = bundle.Components, Edition = bundle.Edition };
            var aiBundle = await TryAiExtractionAsync(listing, cancellationToken).ConfigureAwait(false);

            // An uncertain main product is taken from the AI when it is more certain, as without further parts.
            if (ruleBased.Confidence < _options.AiFallbackThreshold
                && aiBundle is { IsAccessoryOnly: false } && aiBundle.Confidence > ruleBased.Confidence)
            {
                return ApplyFeatures(aiBundle, features, listing) with
                {
                    BundleComponents = aiBundle.BundleComponents.Count > 0 ? aiBundle.BundleComponents : bundle.Components,
                    Edition = aiBundle.Edition ?? bundle.Edition,
                };
            }

            // Parts named by the AI belong to its own main product; with another one they could contain this product.
            if (aiBundle is { BundleComponents.Count: > 0, IsAccessoryOnly: false }
                && (aiBundle.IsDynamicProduct || aiBundle.CatalogId == product.Id))
            {
                ruleBased = ruleBased with
                {
                    BundleComponents = aiBundle.BundleComponents,
                    Edition = aiBundle.Edition ?? bundle.Edition,
                    Notes = [.. ruleBased.Notes, $"Bestandteile des Kombi-Angebots per KI ({_aiProvider!.Name}) erkannt."],
                };
            }

            return ruleBased;
        }

        if (bundle.Edition is not null)
        {
            ruleBased = ruleBased with { Edition = bundle.Edition };
        }

        if (ruleBased.Confidence >= _options.AiFallbackThreshold)
        {
            return ruleBased;
        }

        var aiIdentification = await TryAiExtractionAsync(listing, cancellationToken).ConfigureAwait(false);
        return aiIdentification is not null && aiIdentification.Confidence > ruleBased.Confidence
            ? ApplyFeatures(aiIdentification, features, listing) with { IsAccessoryOnly = ruleBased.IsAccessoryOnly || aiIdentification.IsAccessoryOnly }
            : ruleBased;
    }

    /// <summary>
    /// Identifies a listing whose main product is not in the catalog: by AI when available, otherwise by a search phrase
    /// from the main part of the title.
    /// </summary>
    private async Task<ProductIdentification> IdentifyOutsideCatalogAsync(
        ListingSnapshot listing,
        ListingFeatures features,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        var aiResult = await TryAiExtractionAsync(listing, cancellationToken).ConfigureAwait(false);
        if (aiResult is not null)
        {
            var aiIdentified = ApplyFeatures(aiResult, features, listing);
            return aiIdentified.IsAccessoryOnly ? AsAccessory(aiIdentified) : aiIdentified;
        }

        notes.Add("Kein Produkt aus dem unterstützten Katalog erkannt.");
        var manufacturer = GetAttribute(listing, "Marke");
        var titleBundle = BundleDetector.Split(listing.Title);
        var mainTitle = titleBundle.Components.Count > 0 ? titleBundle.MainSegment : listing.Title;
        var mainTokens = TextNormalizer.Tokenize(mainTitle);
        var unidentified = ProductIdentification.Unidentified(notes) with
        {
            IsAccessoryOnly = ListingFeatureExtractor.IsAccessoryOnly(mainTokens, 0),
            Manufacturer = manufacturer,
            StorageGb = ListingFeatureExtractor.DetectStorageValues(mainTokens).Cast<int?>().FirstOrDefault(),
            SearchQuery = SearchQueryBuilder.FromTitle(BundleDetector.RemoveEdition(mainTitle), manufacturer, _options.MaxSearchQueryWords),
            BundleComponents = titleBundle.Components,
            Edition = titleBundle.Edition,
        };
        var identified = ApplyFeatures(unidentified, features, listing);
        return identified.IsAccessoryOnly ? AsAccessory(identified) : identified;
    }

    /// <summary>
    /// "Controller + PS5" → main part "PS5", further part "Controller", so the product is not valued a second time as
    /// a part of itself. Null when no part is the product.
    /// </summary>
    private BundleSplit? MoveProductToMain(BundleSplit bundle, CatalogProduct product)
    {
        var components = bundle.Components.ToList();
        var index = components.FindIndex(component => component.Kind == BundleComponentKind.Product
            && FindMatches(TextNormalizer.Tokenize(component.Name)).Any(match => match.Product.Id == product.Id));
        if (index < 0)
        {
            return null;
        }

        var own = components[index];
        if (own.Quantity > 1)
        {
            components[index] = own with { Quantity = own.Quantity - 1 };
        }
        else
        {
            components.RemoveAt(index);
        }

        if (BundleDetector.DescribePart(bundle.MainSegment) is { } firstPart)
        {
            // A plain "Controller" is searched as a controller of the product.
            var named = BundleDetector.Split($"{product.Model} + {bundle.MainSegment}", product.Model).Components;
            components.Insert(0, named.Count == 1 ? named[0] : firstPart);
        }

        return bundle with { MainSegment = own.Name, Components = components };
    }

    /// <summary>True when the main part names only <paramref name="product"/> and the other products are parts that can be valued.</summary>
    private bool IsResolvedByBundle(BundleSplit bundle, CatalogProduct product, int otherProducts)
    {
        if (bundle.Components.Count(component => component.CanBeValued) < otherProducts)
        {
            return false;
        }

        var matches = FindMatches(TextNormalizer.Tokenize(bundle.MainSegment));
        return SelectBest(matches) is { } main && main.Product.Id == product.Id
            && matches.All(match => match.Product.Id == product.Id || (match.Start < main.End && match.End > main.Start));
    }

    /// <summary>
    /// Identifies an accessory or peripheral sold on its own (controller, charging station, headset ...) as a product
    /// outside the catalog: by AI when available, otherwise by a search phrase from the title.
    /// </summary>
    private async Task<ProductIdentification> IdentifyAccessoryAsync(
        ListingSnapshot listing,
        ListingFeatures features,
        string? deviceManufacturer,
        CancellationToken cancellationToken)
    {
        var ai = await TryAiExtractionAsync(listing, cancellationToken).ConfigureAwait(false);
        if (ai is { IsDynamicProduct: true })
        {
            return AsAccessory(ApplyFeatures(ai, features, listing));
        }

        var accessory = ProductIdentification.Unidentified(["Zubehör oder Peripherie wird als eigenes Produkt bewertet."]) with
        {
            Manufacturer = deviceManufacturer,
            StorageGb = null,
            SearchQuery = SearchQueryBuilder.FromTitle(listing.Title, deviceManufacturer, _options.MaxSearchQueryWords),
        };
        return AsAccessory(ApplyFeatures(accessory, features, listing));
    }

    /// <summary>The accessory is the product itself, so it is not counted as an included extra.</summary>
    private static ProductIdentification AsAccessory(ProductIdentification product) =>
        product with { IsAccessoryOnly = true, Accessories = [] };

    /// <summary>"Apple" + "iPhone 15 Pro" → "Apple iPhone 15 Pro"; avoids "Apple Apple ...".</summary>
    public static string ComposeSearchQuery(string? manufacturer, string? model)
    {
        var trimmedModel = model?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(manufacturer)
            || TextNormalizer.Normalize(trimmedModel).StartsWith(TextNormalizer.Normalize(manufacturer), StringComparison.Ordinal))
        {
            return trimmedModel;
        }

        return $"{manufacturer.Trim()} {trimmedModel}".Trim();
    }

    private static ListingFeatures DetectFeatures(ListingSnapshot listing, string[] titleTokens, string[] descriptionTokens, string[] featureTokens)
    {
        var defects = ListingFeatureExtractor.DetectDefects(featureTokens);
        var conditionAttribute = listing.Condition ?? GetAttribute(listing, "Zustand");
        var condition = ListingFeatureExtractor.DetectCondition(conditionAttribute, featureTokens, defects.Count > 0);
        if (condition == ItemCondition.Defective && defects.Count == 0)
        {
            defects = ["Als defekt angegeben"];
        }

        var color = ListingFeatureExtractor.DetectColor(titleTokens)
            ?? ListingFeatureExtractor.DetectColor(TextNormalizer.Tokenize(GetAttribute(listing, "Farbe")))
            ?? ListingFeatureExtractor.DetectColor(descriptionTokens);

        return new ListingFeatures(
            defects,
            condition,
            color,
            ListingFeatureExtractor.DetectOriginalPackaging(featureTokens),
            ListingFeatureExtractor.DetectWarranty(featureTokens),
            ListingFeatureExtractor.DetectInvoice(featureTokens),
            ListingFeatureExtractor.DetectAccessories(featureTokens));
    }

    /// <summary>Adds the listing-level features (condition, defects, extras) that do not depend on the product match.</summary>
    private static ProductIdentification ApplyFeatures(ProductIdentification product, ListingFeatures features, ListingSnapshot listing) => product with
    {
        Color = product.Color ?? features.Color,
        BatteryHealthPercent = product.BatteryHealthPercent
            ?? (SupportsBattery(product.Category) ? ListingFeatureExtractor.DetectBatteryHealth($"{listing.Title}\n{listing.Description}") : null),
        Condition = features.Condition != ItemCondition.Unknown ? features.Condition : product.Condition,
        OriginalPackaging = features.OriginalPackaging,
        HasWarranty = features.HasWarranty,
        HasInvoice = features.HasInvoice,
        Accessories = features.Accessories,
        Defects = features.Defects,
    };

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
            var result = await ExtractWithCacheAsync(_aiProvider, listing, cancellationToken).ConfigureAwait(false);
            if (result is null || !result.IsProduct)
            {
                return null;
            }

            // A catalog id must exist in the catalog. Unknown ids are discarded, never trusted.
            // An accessory is never valued as the catalog device it belongs to.
            var product = result.CatalogId is null || result.IsAccessoryOnly ? null : _catalog.FindById(result.CatalogId);
            if (product is null)
            {
                return CreateDynamicProduct(result, _aiProvider.Name);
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
                IsAccessoryOnly = result.IsAccessoryOnly,
                SearchQuery = ComposeSearchQuery(product.Manufacturer, product.Model),
                BundleComponents = result.BundleItems,
                Edition = result.Edition,
                Notes = [$"Produkt per KI ({_aiProvider.Name}) erkannt und gegen den Katalog validiert."],
            };
        }
        // A provider timeout (also an OperationCanceledException) falls back to rule-based results like any other
        // failure; only a cancellation by the caller is passed on.
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "AI extraction failed with provider {Provider}", _aiProvider.Name);
            return null;
        }
    }

    private ProductIdentification? CreateDynamicProduct(AiExtractionResult result, string providerName)
    {
        if (!_options.EnableDynamicProducts || string.IsNullOrWhiteSpace(result.Model))
        {
            return null;
        }

        var manufacturer = string.IsNullOrWhiteSpace(result.Manufacturer) ? null : result.Manufacturer.Trim();
        var model = result.Model.Trim();
        var slug = string.Join('-', TextNormalizer.Tokenize(ComposeSearchQuery(manufacturer, model)));
        if (slug.Length == 0)
        {
            return null;
        }

        var searchQuery = string.IsNullOrWhiteSpace(result.SearchQuery) ? ComposeSearchQuery(manufacturer, model) : result.SearchQuery.Trim();
        return new ProductIdentification
        {
            IsIdentified = true,
            CatalogId = ProductIdentification.DynamicIdPrefix + slug,
            Category = result.Category,
            Manufacturer = manufacturer,
            Model = model,
            StorageGb = result.StorageGb is > 0 and <= 65536 ? result.StorageGb : null,
            Condition = result.Condition,
            Confidence = Math.Clamp(result.Confidence, 0, _options.MaxAiConfidence),
            Method = IdentificationMethod.Llm,
            IsAccessoryOnly = result.IsAccessoryOnly,
            SearchQuery = searchQuery.Length > 120 ? searchQuery[..120] : searchQuery,
            BundleComponents = result.IsAccessoryOnly ? [] : result.BundleItems,
            Edition = result.Edition,
            Notes = [$"Produkt nicht im Katalog – per KI ({providerName}) erkannt. Bitte Modell prüfen."],
        };
    }

    private async Task<AiExtractionResult?> ExtractWithCacheAsync(
        IProductExtractionAiProvider provider,
        ListingSnapshot listing,
        CancellationToken cancellationToken)
    {
        var cacheKey = $"ai-extraction:v3:{provider.Name}:{HashListingText(listing)}";
        if (_cache is not null)
        {
            var cached = await _cache.GetAsync<CachedAiExtraction>(cacheKey, cancellationToken).ConfigureAwait(false);
            if (cached is not null)
            {
                return cached.Result;
            }
        }

        var untrusted = new UntrustedListingText(listing.Title, listing.Description, listing.Attributes);
        var result = await provider.ExtractAsync(untrusted, _catalog.Products, cancellationToken).ConfigureAwait(false);
        if (_cache is not null)
        {
            await _cache.SetAsync(cacheKey, new CachedAiExtraction(result), _options.AiResultCacheDuration, CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    private static string HashListingText(ListingSnapshot listing)
    {
        var builder = new StringBuilder().Append(listing.Title).Append('\n').Append(listing.Description).Append('\n');
        foreach (var (key, value) in listing.Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            builder.Append(key).Append('=').Append(value).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..32];
    }

    private sealed record CachedAiExtraction(AiExtractionResult? Result);

    private sealed record ListingFeatures(
        IReadOnlyList<string> Defects,
        ItemCondition Condition,
        string? Color,
        bool? OriginalPackaging,
        bool HasWarranty,
        bool HasInvoice,
        IReadOnlyList<string> Accessories);

    private sealed record AliasMatch(CatalogProduct Product, double Score, int Length, int Start, int End);
}
