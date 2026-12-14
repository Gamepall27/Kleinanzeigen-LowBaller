using LowBaller.Application.Identification;
using LowBaller.Domain.Products;

namespace LowBaller.UnitTests.Identification;

public sealed class BundleDetectorTests
{
    [Fact]
    public void Splits_console_bundle_into_parts_with_quantities()
    {
        var split = BundleDetector.Split("xbox Series X Halo Edition + TMX Lenkrad + 2 Controller + Spiele", "Xbox Series X");

        Assert.Equal("xbox Series X Halo Edition", split.MainSegment);
        Assert.Equal("Halo Edition", split.Edition);
        Assert.Collection(
            split.Components,
            wheel =>
            {
                Assert.Equal(BundleComponentKind.Accessory, wheel.Kind);
                Assert.Equal("TMX Lenkrad", wheel.SearchQuery);
            },
            controllers =>
            {
                Assert.Equal(BundleComponentKind.Accessory, controllers.Kind);
                Assert.Equal(2, controllers.Quantity);
                // A single "X" is a filler word in search phrases; Series X|S controllers are the same anyway.
                Assert.Equal("Xbox Series Controller", controllers.SearchQuery);
            },
            games =>
            {
                Assert.Equal(BundleComponentKind.Unspecified, games.Kind);
                Assert.False(games.CanBeValued);
            });
    }

    [Theory]
    [InlineData("PS5 Digital 2 Controller", 2)]
    [InlineData("PS5 Disc + 2x Controller", 2)]
    [InlineData("PS5 Disc und zwei Controller", 2)]
    [InlineData("PS5 Disc inkl. Controller", 1)]
    public void Detects_controller_count(string title, int expected)
    {
        var split = BundleDetector.Split(title, "PlayStation 5 (Disc)");

        var controller = Assert.Single(split.Components);
        Assert.Equal(expected, controller.Quantity);
        Assert.Equal("PlayStation 5 Controller", controller.SearchQuery);
    }

    [Theory]
    [InlineData("iPhone 15 Pro 256GB mit Hülle und Ladekabel")]
    [InlineData("iPhone 15 Pro inkl. OVP + Rechnung")]
    [InlineData("Gaming Laptop i7, 16GB RAM, RTX 3060")]
    [InlineData("Gaming Laptop mit RTX 3060 und 16 GB RAM")]
    [InlineData("PS5 Digital Edition")]
    [InlineData("Samsung Galaxy S23 128GB + 8GB")]
    public void Ignores_minor_extras_and_specs(string title)
    {
        Assert.Empty(BundleDetector.Split(title).Components);
    }

    [Fact]
    public void Named_peripherals_are_accessories_with_their_own_search_phrase()
    {
        var controller = Assert.Single(BundleDetector.Split("PS5 + Sony DualSense Controller", "PlayStation 5").Components);

        Assert.Equal(BundleComponentKind.Accessory, controller.Kind);
        Assert.Equal("Sony DualSense Controller", controller.SearchQuery);
    }

    [Theory]
    [InlineData("Gaming Laptop mit beleuchteter Tastatur")]
    public void Features_after_mit_are_not_parts(string title)
    {
        Assert.Empty(BundleDetector.Split(title).Components);
    }

    [Theory]
    [InlineData("Samsung Galaxy S24+ 256GB + Galaxy Watch 6", "Samsung Galaxy S24+ 256GB", "Galaxy Watch 6")]
    [InlineData("Galaxy Watch 6 + Galaxy S24+", "Galaxy Watch 6", "Galaxy S24+")]
    [InlineData("PS5+Controller", "PS5", "Controller")]
    [InlineData("PS5+ 2 Controller", "PS5", "Controller")]
    public void A_plus_attached_to_a_model_is_not_a_separator(string title, string main, string part)
    {
        var split = BundleDetector.Split(title);

        Assert.Equal(main, split.MainSegment);
        Assert.Equal(part, Assert.Single(split.Components).Name);
    }

    [Theory]
    [InlineData("Samsung Galaxy S24+ 256GB")]
    [InlineData("Samsung Galaxy S24+256GB")]
    public void A_plus_model_alone_is_no_bundle(string title)
    {
        Assert.Empty(BundleDetector.Split(title).Components);
    }

    [Fact]
    public void Variant_editions_are_not_special_editions()
    {
        Assert.Null(BundleDetector.Split("PS5 Digital Edition + Controller").Edition);
        Assert.Equal("Spider-Man Edition", BundleDetector.Split("PS5 Spider-Man Edition").Edition);
    }

    [Fact]
    public void Named_games_are_valued()
    {
        var split = BundleDetector.Split("Nintendo Switch OLED + Spiel Zelda Tears of the Kingdom", "Nintendo Switch OLED");

        var game = Assert.Single(split.Components);
        Assert.Equal(BundleComponentKind.Game, game.Kind);
        Assert.Equal("Zelda Tears of Kingdom", game.SearchQuery);
    }
}
