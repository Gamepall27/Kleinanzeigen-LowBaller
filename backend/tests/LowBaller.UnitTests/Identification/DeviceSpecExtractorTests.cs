using LowBaller.Application.Identification;
using LowBaller.Application.Valuation;
using LowBaller.Domain.Products;
using LowBaller.UnitTests.Support;
using LowBaller.Application.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Identification;

public sealed class DeviceSpecExtractorTests
{
    [Fact]
    public void Reads_brand_model_and_configuration()
    {
        var device = DeviceSpecExtractor.Describe("MSI Katana GF66 Gaming Laptop i5-12450H RTX 3050 16GB RAM 512GB SSD 15,6 Zoll 144Hz");

        Assert.Equal("MSI", device.Brand);
        Assert.Equal("Katana GF66", device.ModelLine);
        Assert.Equal("Intel Core i5-12450H", device.Specs.Cpu);
        Assert.Equal("NVIDIA GeForce RTX 3050", device.Specs.Gpu);
        Assert.Equal(16, device.Specs.RamGb);
        Assert.Equal(512, device.Specs.StorageGb);
        Assert.Equal(15.6, device.Specs.DisplayInches);
        Assert.Equal(144, device.Specs.RefreshRateHz);
        Assert.True(device.MentionsLaptop);
    }

    [Fact]
    public void Reads_the_kleinanzeigen_style_title()
    {
        var device = DeviceSpecExtractor.Describe("Gaming-Laptop i5-12. Gen RTX 3050 16 GB RAM 15,6 Zoll 500 GB");

        Assert.Null(device.Brand);
        Assert.Equal("Intel Core i5 (12. Gen)", device.Specs.Cpu);
        Assert.Equal("NVIDIA GeForce RTX 3050", device.Specs.Gpu);
        Assert.Equal(16, device.Specs.RamGb);
        Assert.Equal(500, device.Specs.StorageGb);
        Assert.Equal(15.6, device.Specs.DisplayInches);
    }

    [Theory]
    [InlineData("Gaming PC Ryzen 7 7800X3D RX 7900 XTX 32GB", "AMD Radeon RX 7900XTX")]
    [InlineData("Gaming PC Ryzen 7 7800X3D RX 7900XT 32GB", "AMD Radeon RX 7900XT")]
    [InlineData("Gaming PC Ryzen 5 RX 6600 16GB", "AMD Radeon RX 6600")]
    public void Keeps_the_full_radeon_suffix(string text, string gpu) =>
        Assert.Equal(gpu, DeviceSpecExtractor.Describe(text).Specs.Gpu);

    [Theory]
    [InlineData("Lenovo Legion 5 Ryzen 7 5800H RTX 3060 16 GB / 1TB", "Lenovo", "Legion 5", "AMD Ryzen 7 5800H", "NVIDIA GeForce RTX 3060", 16, 1024)]
    [InlineData("Dell G15 15,6 Zoll i7-12700H / RTX 3050 Ti / 16 GB / 512GB", "Dell", "G15", "Intel Core i7-12700H", "NVIDIA GeForce RTX 3050 Ti", 16, 512)]
    [InlineData("ASUS TUF Gaming F15 GeForce GTX 1650 Core i5 8GB DDR4", "ASUS", "TUF Gaming F15", "Intel Core i5", "NVIDIA GeForce GTX 1650", 8, null)]
    public void Reads_other_brands(string text, string brand, string line, string cpu, string gpu, int ram, int? storage)
    {
        var device = DeviceSpecExtractor.Describe(text);

        Assert.Equal(brand, device.Brand);
        Assert.Equal(line, device.ModelLine);
        Assert.Equal(cpu, device.Specs.Cpu);
        Assert.Equal(gpu, device.Specs.Gpu);
        Assert.Equal(ram, device.Specs.RamGb);
        Assert.Equal(storage, device.Specs.StorageGb);
    }

    [Fact]
    public void Stronger_components_score_higher()
    {
        var rtx3050 = DeviceSpecExtractor.Describe("i5-12450H RTX 3050").Specs.PerformanceScore;
        var rtx4060 = DeviceSpecExtractor.Describe("i7-13620H RTX 4060").Specs.PerformanceScore;
        var office = DeviceSpecExtractor.Describe("Laptop i5-1135G7 8GB RAM").Specs.PerformanceScore;

        Assert.True(rtx4060 > rtx3050);
        Assert.True(rtx3050 > office);
    }

    [Fact]
    public void Reads_eleventh_generation_office_processors()
    {
        Assert.Equal("Intel Core i5-1135G7", DeviceSpecExtractor.Describe("Lenovo ThinkPad i5-1135G7 8GB").Specs.Cpu);
    }

    [Fact]
    public void Builds_a_cross_brand_search_phrase()
    {
        var specs = DeviceSpecExtractor.Describe("i5-12450H RTX 3050 16GB RAM").Specs;

        Assert.Equal("Laptop RTX 3050 i5", DeviceSpecExtractor.SpecSearchQuery(specs, laptop: true));
    }
}

public sealed class ComponentPerformanceIndexTests
{
    [Theory]
    [InlineData("Intel Core i5-12450H", 50)]
    [InlineData("Intel Core i7-2670QM", 23)]
    [InlineData("AMD Ryzen 7 5800H", 60)]
    public void Processors_come_from_blender_open_data(string cpu, double expected)
    {
        var score = ComponentPerformanceIndex.Shared.Processor(cpu);

        Assert.NotNull(score);
        Assert.False(score.IsEstimate);
        Assert.Equal("Blender Open Data", score.Source);
        Assert.InRange(score.Index, expected * 0.85, expected * 1.15);
    }

    [Fact]
    public void Laptop_graphics_are_slower_than_desktop_graphics_of_the_same_name()
    {
        var laptop = ComponentPerformanceIndex.Shared.Graphics("NVIDIA GeForce RTX 3050", laptop: true)!;
        var desktop = ComponentPerformanceIndex.Shared.Graphics("NVIDIA GeForce RTX 3050", laptop: false)!;
        var rtx4060 = ComponentPerformanceIndex.Shared.Graphics("NVIDIA GeForce RTX 4060", laptop: true)!;

        Assert.Equal(45, laptop.Index, 1);
        Assert.True(desktop.Index > laptop.Index);
        Assert.InRange(rtx4060.Index, 65, 95);
    }

    [Fact]
    public void A_generation_without_model_number_uses_the_median_of_that_generation()
    {
        var score = ComponentPerformanceIndex.Shared.Processor("Intel Core i5 (12. Gen)")!;

        Assert.True(score.IsEstimate);
        Assert.Contains("i5-12xxxH", score.Source, StringComparison.Ordinal);
        Assert.InRange(score.Index, 40, 65);
    }

    [Fact]
    public void Unknown_chips_have_no_score_until_an_estimate_is_added()
    {
        var index = new ComponentPerformanceIndex(TestBlenderData());
        Assert.Null(index.Graphics("NVIDIA GeForce GT 630M", laptop: true));

        index.AddEstimate(ComponentKind.Graphics, "NVIDIA GeForce GT 630M", laptop: true, new ComponentScore(9, "KI-Schätzung", false));

        var score = index.Graphics("NVIDIA GeForce GT 630M", laptop: true)!;
        Assert.True(score.IsEstimate);
        Assert.Equal(9, score.Index);

        // A desktop needs an estimate of its own.
        Assert.Null(index.Graphics("NVIDIA GeForce GT 630M", laptop: false));
        Assert.Null(index.FindEstimate(ComponentKind.Graphics, "NVIDIA GeForce GT 630M", laptop: false));
    }

    [Fact]
    public void Older_blender_versions_fill_gaps_converted_to_the_newest_scale()
    {
        var shared = Enumerable.Range(0, 12).Select(i => ($"Intel Core i5-{8000 + i}H", 10.0 + i, 5)).ToList();
        var data = new BlenderBenchmarkData("test",
        [
            new BlenderVersionData("4.5.0", [.. shared.Select(r => (r.Item1, r.Item2 * 2, 5)), ("Intel Core i5-12450H", 100, 50)], [("NVIDIA GeForce RTX 3050 Laptop GPU", 1000, 50)]),
            new BlenderVersionData("3.3.0", [.. shared, ("Intel Core i7-2670QM CPU @ 2.20GHz", 15, 3)], []),
        ]);

        var index = new ComponentPerformanceIndex(data);

        // 15 in the old version is 30 on the new scale: 50 × (30 / 100)^0.55.
        Assert.Equal(50 * Math.Pow(0.3, ComponentPerformanceIndex.Compression), index.Processor("Intel Core i7-2670QM")!.Index, 3);
    }

    private static BlenderBenchmarkData TestBlenderData() => new("test",
    [
        new BlenderVersionData("4.5.0", [("Intel Core i5-12450H", 100, 50)], [("NVIDIA GeForce RTX 3050 Laptop GPU", 1000, 50)]),
    ]);
}

public sealed class DeviceIdentificationTests
{
    private const string AcerDescription = """
        >Vorwort:
        *Markengerät von Acer
        *Solider Intel Core i7 QuadCore
        >Hardware-Details:
        Gerätebezeichnung: Acer Aspire 5755G-2674G50Mtks
        Display: 15.6" / LED / WXGA
        Prozessor: Intel Core i7 2670Qm / QuadCore / 4x bzw. 8x 2.20GHz
        Arbeitsspeicher: 8GB
        Grafikkarte 1: Nvidia GeForce GT 630M / 2GB
        Grafikkarte 2: Intel HD 3000
        Festplatte: 500GB / 2,5" / Sata HDD
        """;

    [Fact]
    public async Task Exact_components_deep_in_the_description_beat_vague_ones_in_the_title()
    {
        var listing = TestData.Listing("Notebook Acer Aspire 5755G 15.6 Intel Core i7 8GB GeForceGT Win11", AcerDescription);

        var result = await TestData.CreateIdentificationService().IdentifyAsync(listing, CancellationToken.None);

        Assert.Equal("Acer", result.Manufacturer);
        Assert.Equal("Aspire 5755G", result.Model);
        Assert.Equal("Intel Core i7-2670QM", result.Specs!.Cpu);
        Assert.Equal("Blender Open Data", result.Specs.CpuScoreSource);
        Assert.Equal("NVIDIA GeForce GT 630M", result.Specs.Gpu);
        Assert.Equal(8, result.Specs.RamGb);
        Assert.Equal(500, result.Specs.StorageGb);
        Assert.Equal(15.6, result.Specs.DisplayInches);
    }

    [Fact]
    public async Task An_estimated_chip_does_not_push_a_spec_only_computer_below_the_valuation_threshold()
    {
        var service = new ProductIdentificationService(
            TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance,
            scoreEstimator: new FakeEstimator(), performanceIndex: new ComponentPerformanceIndex(ComponentPerformanceIndexTestsData.Snapshot));

        var result = await service.IdentifyAsync(TestData.Listing("Laptop i7-2670QM GT 630M"), CancellationToken.None);

        Assert.NotNull(result.Specs!.GpuScore);
        Assert.True(result.Confidence >= new LowBaller.Application.Valuation.ValuationOptions().MinimumIdentificationConfidence, $"Confidence {result.Confidence}");
    }

    [Fact]
    public async Task The_ai_estimates_chips_missing_from_blender_open_data()
    {
        var estimator = new FakeEstimator();
        var index = new ComponentPerformanceIndex(ComponentPerformanceIndexTestsData.Snapshot);
        var service = new ProductIdentificationService(
            TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance,
            scoreEstimator: estimator, performanceIndex: index);

        var result = await service.IdentifyAsync(TestData.Listing("Notebook Acer Aspire 5755G 15.6 Intel Core i7 8GB GeForceGT Win11", AcerDescription), CancellationToken.None);

        Assert.Equal(["NVIDIA GeForce GT 630M"], estimator.Asked);
        Assert.Equal(9, result.Specs!.GpuScore);
        Assert.StartsWith("KI-Schätzung", result.Specs.GpuScoreSource, StringComparison.Ordinal);
        Assert.Contains(result.Notes, note => note.Contains("GT 630M nicht in Blender Open Data", StringComparison.Ordinal));

        // Cached in the index: comparable offers with the same chip are scored without asking again.
        Assert.Equal(9, DeviceSpecExtractor.Describe("Laptop GT 630M i7-2670QM", index: index).Specs.GpuScore);
    }

    [Fact]
    public async Task A_remembered_estimate_lowers_the_confidence_like_a_new_one()
    {
        var service = new ProductIdentificationService(
            TestData.Catalog, Options.Create(new IdentificationOptions()), NullLogger<ProductIdentificationService>.Instance,
            scoreEstimator: new FakeEstimator(), performanceIndex: new ComponentPerformanceIndex(ComponentPerformanceIndexTestsData.Snapshot));
        var listing = TestData.Listing("Acer Laptop i7-2670QM GT 630M");

        var first = await service.IdentifyAsync(listing, CancellationToken.None);
        var second = await service.IdentifyAsync(listing, CancellationToken.None);

        Assert.Equal(0.54, first.Confidence);
        Assert.Equal(first.Confidence, second.Confidence);
        Assert.Equal(first.Notes, second.Notes);
    }

    [Theory]
    [InlineData("RTX 3050", true)]
    [InlineData("i5-12450H 16GB RAM", true)]
    [InlineData("Gigabyte RTX 3050", true)]
    [InlineData("Sapphire Pulse RX 6600", true)]
    [InlineData("Samsung 16GB RAM", true)]
    [InlineData("Lenovo ThinkPad i5-8250U", false)]
    [InlineData("Lenovo i5-8250U", false)]
    [InlineData("Laptop RTX 3050", false)]
    [InlineData("iPhone 8 64GB", false)]
    [InlineData("Samsung Galaxy Watch 6", false)]
    public void Tells_configuration_parts_from_devices(string text, bool expected)
    {
        Assert.Equal(expected, DeviceSpecExtractor.IsSpecFragment(text));
    }

    [Fact]
    public async Task A_second_computer_stays_a_part_of_the_bundle()
    {
        var result = await TestData.CreateIdentificationService().IdentifyAsync(
            TestData.Listing("MSI Katana Laptop i5-12450H + Lenovo ThinkPad i5-8250U"), CancellationToken.None);

        Assert.Equal("MSI", result.Manufacturer);
        Assert.Equal("Intel Core i5-12450H", result.Specs!.Cpu);
        Assert.Equal("Lenovo ThinkPad i5-8250U", Assert.Single(result.BundleComponents).Name);
    }

    [Theory]
    [InlineData("MSI Modern Laptop i5-12450H + Lenovo Legion Laptop i7-12700H RTX 3060", null, null)]
    [InlineData("MSI Modern Laptop i5-12450H + Lenovo Legion Laptop i7-12700H RTX 3060", "Der Lenovo hat eine RTX 3060.", null)]
    [InlineData("MSI Modern Laptop i5-12450H + Lenovo Legion Laptop mit i7-12700H und RTX 3060", null, null)]
    [InlineData("MSI Katana i5-12450H + RTX 3050 + Lenovo Legion Laptop i7-12700H RTX 3060", null, "NVIDIA GeForce RTX 3050")]
    [InlineData("MSI Katana Laptop i5-12450H + RTX 3050", null, "NVIDIA GeForce RTX 3050")]
    public async Task Another_computer_of_the_offer_does_not_lend_its_components(string title, string? description, string? expectedGpu)
    {
        var result = await TestData.CreateIdentificationService().IdentifyAsync(TestData.Listing(title, description), CancellationToken.None);

        Assert.Equal("MSI", result.Manufacturer);
        Assert.Equal("Intel Core i5-12450H", result.Specs!.Cpu);
        Assert.Equal(expectedGpu, result.Specs.Gpu);
    }

    [Theory]
    [InlineData("Dyson V11 Absolute + MSI Katana Laptop i5-12450H RTX 3050", "MSI Katana")]
    [InlineData("Dyson V11 + Lenovo ThinkPad i5-8250U 8GB RAM", "Lenovo ThinkPad")]
    public async Task A_computer_in_a_further_part_does_not_turn_the_main_product_into_a_computer(string title, string component)
    {
        var result = await TestData.CreateIdentificationService().IdentifyAsync(TestData.Listing(title), CancellationToken.None);

        Assert.Null(result.Specs);
        Assert.StartsWith("Dyson V11", result.SearchQuery, StringComparison.Ordinal);
        Assert.StartsWith(component, Assert.Single(result.BundleComponents).Name, StringComparison.Ordinal);
    }

    private sealed class FakeEstimator : IComponentScoreEstimator
    {
        public List<string> Asked { get; } = [];

        public bool IsEnabled => true;

        public string Name => "KI-Schätzung, Test";

        public Task<ComponentScore?> EstimateAsync(ComponentKind kind, string component, bool laptop, IReadOnlyList<(string Name, double Index)> references, CancellationToken cancellationToken)
        {
            Asked.Add(component);
            Assert.True(references.Count >= 3);
            return Task.FromResult<ComponentScore?>(new ComponentScore(9, Name, true));
        }
    }

    [Fact]
    public async Task A_graphics_card_sold_on_its_own_is_not_a_computer()
    {
        var result = await TestData.CreateIdentificationService().IdentifyAsync(TestData.Listing("Gigabyte RTX 3050 Eagle 8GB"), CancellationToken.None);

        Assert.Null(result.Specs);
    }

    [Fact]
    public async Task A_laptop_gets_brand_model_and_configuration_from_title_and_description()
    {
        var listing = TestData.Listing("Gaming-Laptop i5-12. Gen RTX 3050 16 GB RAM 15,6 Zoll 500 GB") with
        {
            Description = "Verkaufe meinen MSI Katana GF66 Gaming Laptop mit RTX 3050, 144Hz Display.",
        };

        var result = await TestData.CreateIdentificationService().IdentifyAsync(listing, CancellationToken.None);

        Assert.Equal(ProductCategory.Laptop, result.Category);
        Assert.Equal("MSI", result.Manufacturer);
        Assert.Equal("Katana GF66", result.Model);
        Assert.Equal("MSI Katana GF66", result.SearchQuery);
        Assert.Equal(500, result.Specs!.StorageGb);
        Assert.Equal(144, result.Specs.RefreshRateHz);
        Assert.Null(result.StorageGb);
    }
}

public sealed class DeviceComparisonTests
{
    private static readonly ProductIdentification Katana = new()
    {
        IsIdentified = true,
        CatalogId = "dyn:msi-katana-gf66",
        Category = ProductCategory.Laptop,
        Manufacturer = "MSI",
        Model = "Katana GF66",
        Confidence = 0.7,
        Method = IdentificationMethod.FreeText,
        Specs = DeviceSpecExtractor.Describe("i5-12450H RTX 3050 16GB RAM 512GB SSD", laptop: true).Specs,
    };

    [Fact]
    public void Same_model_same_configuration_counts_fully()
    {
        var result = DeviceComparison.Compare(Katana, "MSI Katana GF66 i5-12450H RTX 3050 16GB RAM 512GB SSD");

        Assert.Equal(DeviceComparison.SameModelSameConfiguration, result.Match);
        Assert.Null(result.ExclusionReason);
        Assert.Equal(1, result.Similarity, 2);
        Assert.Equal(1, result.PriceFactor, 2);
    }

    [Fact]
    public void Same_model_with_a_stronger_card_counts_less_and_is_converted_down()
    {
        var result = DeviceComparison.Compare(Katana, "MSI Katana GF66 i5-12450H RTX 3060 16GB RAM");

        Assert.Equal(DeviceComparison.SameModelOtherConfiguration, result.Match);
        Assert.InRange(result.Similarity, 0.3, 0.79);
        Assert.InRange(result.PriceFactor, 0.75, 0.95);
    }

    [Fact]
    public void Other_brand_with_the_same_card_counts_less_than_the_same_model()
    {
        var sameModel = DeviceComparison.Compare(Katana, "MSI Katana GF66 i5-12500H RTX 3050 16GB RAM");
        var otherBrand = DeviceComparison.Compare(Katana, "Lenovo LOQ 15 i5-12450H RTX 3050 16GB RAM");

        Assert.Equal(DeviceComparison.OtherModelSimilarConfiguration, otherBrand.Match);
        Assert.True(otherBrand.Similarity < sameModel.Similarity);
    }

    [Theory]
    [InlineData("ASUS ROG Strix i9-13980HX RTX 4080 32GB RAM", "Deutlich stärkere Komponenten")]
    [InlineData("Lenovo IdeaPad i3-1115G4 8GB RAM", "Deutlich schwächere Komponenten")]
    [InlineData("Gaming Laptop wie neu", "Konfiguration nicht erkennbar")]
    public void Very_different_or_unreadable_devices_are_excluded(string title, string reason)
    {
        Assert.Equal(reason, DeviceComparison.Compare(Katana, title).ExclusionReason);
    }

    [Theory]
    [InlineData("MSI GeForce RTX 3050 Ventus 2X 8GB GDDR6")]
    [InlineData("ASUS TUF Gaming GeForce RTX 3050 OC Grafikkarte für PC")]
    [InlineData("NVIDIA RTX 3050 Laptop GPU Ersatz")]
    [InlineData("Intel Core i5-12450H Prozessor")]
    public void Standalone_components_are_excluded(string title)
    {
        Assert.Equal("Einzelne Komponente, kein vollständiges Gerät", DeviceComparison.Compare(Katana, title).ExclusionReason);
    }

    [Theory]
    [InlineData("Gaming Laptop RTX 3050")]
    [InlineData("MSI Katana GF66 RTX 3050 Laptop GPU")]
    [InlineData("ASUS TUF Gaming F15 RTX 3050")]
    [InlineData("Notebook 15,6 Zoll RTX 3050")]
    [InlineData("Gaming-PC RTX 3050 16GB")]
    public void Computers_without_a_named_processor_are_kept(string title)
    {
        Assert.Null(DeviceComparison.Compare(Katana, title).ExclusionReason);
    }

    [Theory]
    [InlineData("Gaming-PC i5-12450H RTX 3050 16GB RAM", false)]
    [InlineData("Gaming Laptop i5-12450H RTX 3050 16GB RAM", true)]
    [InlineData("MSI Katana GF66 i5-12450H RTX 3050 16GB RAM", null)]
    public void Graphics_are_scored_by_the_type_of_the_offer(string title, bool? laptop)
    {
        Assert.Equal(laptop, DeviceSpecExtractor.DetectLaptop(title));

        // A desktop card of the same name is faster, so its price is converted down.
        var factor = DeviceComparison.Compare(Katana, title).PriceFactor;
        Assert.Equal(laptop == false, factor < 0.99);
    }

    [Fact]
    public void A_gaming_laptop_is_no_comparable_for_one_with_integrated_graphics()
    {
        var office = Katana with { Specs = DeviceSpecExtractor.Describe("i5-12450H 16GB RAM", laptop: true).Specs };

        Assert.Equal("Deutlich stärkere Komponenten", DeviceComparison.Compare(office, "Lenovo LOQ 15 i5-12450H RTX 3050 16GB RAM").ExclusionReason);
        Assert.Equal(DeviceComparison.SameModelSameConfiguration, DeviceComparison.Compare(office, "MSI Katana GF66 i5-12450H 16GB RAM").Match);
    }

    [Fact]
    public void Another_processor_of_the_same_tier_is_another_configuration()
    {
        var result = DeviceComparison.Compare(Katana, "MSI Katana GF66 i5-12500H RTX 3050 16GB RAM");

        Assert.Equal(DeviceComparison.SameModelOtherConfiguration, result.Match);
    }

    [Theory]
    [InlineData("Intel Core i5-12450H", "Intel Core i5-12500H", false)]
    [InlineData("Intel Core i5-12450H", "Intel Core i5", true)]
    [InlineData("Intel Core i5-12450H", "Intel Core i5 (12. Gen)", true)]
    [InlineData("Intel Core i5-1135G7", "Intel Core i5 (12. Gen)", false)]
    [InlineData("Intel Core i5-8250U", "Intel Core i5 (8. Gen)", true)]
    [InlineData("Intel Core i7", "Intel Core i5", false)]
    [InlineData("AMD Ryzen 7 5800H", "AMD Ryzen 7", true)]
    [InlineData("Apple M2", "Apple M2 Pro", false)]
    public void Processors_are_compared_by_their_full_name(string a, string b, bool expected)
    {
        Assert.Equal(expected, DeviceSpecExtractor.MayBeSameProcessor(a, b));
        Assert.Equal(expected, DeviceSpecExtractor.MayBeSameProcessor(b, a));
    }
}

internal static class ComponentPerformanceIndexTestsData
{
    /// <summary>The shipped snapshot, for an index of its own that tests may add estimates to.</summary>
    public static BlenderBenchmarkData Snapshot { get; } = LoadSnapshot();

    private static BlenderBenchmarkData LoadSnapshot()
    {
        using var stream = typeof(ComponentPerformanceIndex).Assembly.GetManifestResourceStream("LowBaller.Application.Valuation.Data.blender-opendata.json")!;
        using var json = System.Text.Json.JsonDocument.Parse(stream);
        return ComponentPerformanceIndex.Parse(json.RootElement);
    }
}
