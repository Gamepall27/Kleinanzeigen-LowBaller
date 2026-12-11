using LowBaller.UnitTests.Support;

namespace LowBaller.UnitTests.Identification;

public sealed class CatalogConsistencyTests
{
    public static TheoryData<string> ProductIds()
    {
        var data = new TheoryData<string>();
        foreach (var product in TestData.Catalog.Products)
        {
            data.Add(product.Id);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ProductIds))]
    public async Task Every_catalog_model_name_identifies_itself(string id)
    {
        var product = TestData.Catalog.FindById(id)!;
        var storage = product.BaseStorageGb is { } gb ? $" {gb} GB" : string.Empty;
        var result = await TestData.CreateIdentificationService().IdentifyAsync(TestData.Listing(product.Model + storage), CancellationToken.None);

        Assert.Equal(id, result.CatalogId);
    }

    [Fact]
    public void Every_product_has_simulation_anchor() =>
        Assert.All(TestData.Catalog.Products, p => Assert.True(p.SimulationAnchorPriceEur > 0, p.Id));

    [Fact]
    public void Catalog_covers_all_initial_categories() =>
        Assert.Equal(10, TestData.Catalog.Products.Select(p => p.Category).Distinct().Count());
}
