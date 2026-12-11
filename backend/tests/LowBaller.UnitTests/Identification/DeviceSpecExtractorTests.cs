using LowBaller.Application.Identification;
using LowBaller.Application.Valuation;
using LowBaller.Domain.Products;
using LowBaller.UnitTests.Support;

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
        Assert.Equal("NVIDIA RTX 3050", device.Specs.Gpu);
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
        Assert.Equal("NVIDIA RTX 3050", device.Specs.Gpu);
        Assert.Equal(16, device.Specs.RamGb);
        Assert.Equal(500, device.Specs.StorageGb);
        Assert.Equal(15.6, device.Specs.DisplayInches);
    }

    [Theory]
    [InlineData("Lenovo Legion 5 Ryzen 7 5800H RTX 3060 16 GB / 1TB", "Lenovo", "Legion 5", "AMD Ryzen 7 5800H", "NVIDIA RTX 3060", 16, 1024)]
    [InlineData("Dell G15 15,6 Zoll i7-12700H / RTX 3050 Ti / 16 GB / 512GB", "Dell", "G15", "Intel Core i7-12700H", "NVIDIA RTX 3050 Ti", 16, 512)]
    [InlineData("ASUS TUF Gaming F15 GeForce GTX 1650 Core i5 8GB DDR4", "ASUS", "TUF Gaming F15", "Intel Core i5", "NVIDIA GTX 1650", 8, null)]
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

public sealed class DeviceIdentificationTests
{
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
        Specs = DeviceSpecExtractor.Describe("i5-12450H RTX 3050 16GB RAM 512GB SSD").Specs,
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
}
