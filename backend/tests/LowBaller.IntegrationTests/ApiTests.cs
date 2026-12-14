using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LowBaller.IntegrationTests;

/// <summary>
/// The API without network access: the Blender Open Data snapshot is used as shipped, and real credentials in the
/// developer's environment are ignored, so the tests never send requests to eBay, Claude or Ollama.
/// </summary>
public sealed class OfflineApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Own settings folder per test run, so tests never touch the real LowBaller settings.</summary>
    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "lowballer-api-test-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("BlenderOpenData:RefreshOnline", "false");
        builder.UseSetting("LowBaller:DataDirectory", DataDirectory);

        // Real credentials in the environment of a developer machine must not change what the tests see.
        foreach (var name in new[] { "EBAY_CLIENT_ID", "EBAY_CLIENT_SECRET", "ANTHROPIC_API_KEY", "OLLAMA_URL" })
        {
            builder.UseSetting(name, string.Empty);
        }

        builder.UseSetting("EBAY_FAKE_API", "false");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}

public sealed class ApiTests(OfflineApiFactory factory) : IClassFixture<OfflineApiFactory>
{
    // The simulator is off by default; the API tests use it because they run without real credentials.
    private readonly HttpClient _client = factory
        .WithWebHostBuilder(builder => builder.UseSetting("MarketData:Mock:Enabled", "true"))
        .CreateClient();

    private static object Listing(string id, string title, decimal? price = 650, string priceKind = "Negotiable") => new
    {
        listingId = id,
        url = $"https://www.kleinanzeigen.de/s-anzeige/test/{id}-173-1234",
        title,
        description = "Sehr guter Zustand, mit OVP.",
        price,
        priceKind,
        attributes = new Dictionary<string, string> { ["Zustand"] = "Sehr Gut" },
    };

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Analyze_returns_valuation_with_simulated_flag()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/listings/analyze", new { listings = new[] { Listing("1001", "Apple iPhone 15 Pro 256GB Titan Blau") } });
        response.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.True(root.GetProperty("containsSimulatedData").GetBoolean());

        var result = root.GetProperty("results")[0];
        Assert.Equal("Analyzed", result.GetProperty("status").GetString());
        Assert.Equal("1001", result.GetProperty("listingId").GetString());
        Assert.True(result.GetProperty("isSimulated").GetBoolean());

        var valuation = result.GetProperty("valuation");
        Assert.True(valuation.GetProperty("estimatedMarketValue").GetDecimal() > 0);
        Assert.True(valuation.GetProperty("lowerMarketValue").GetDecimal() <= valuation.GetProperty("upperMarketValue").GetDecimal());
        Assert.InRange(valuation.GetProperty("confidenceScore").GetInt32(), 0, 100);
        Assert.True(valuation.GetProperty("comparableListings").GetArrayLength() > 0);
        Assert.Equal("Simulation (simuliert)", valuation.GetProperty("dataSources")[0].GetString());
        Assert.False(string.IsNullOrEmpty(result.GetProperty("rating").GetString()));
        Assert.True(result.GetProperty("negotiation").GetProperty("aggressiveOffer").GetDecimal() > 0);
    }

    [Fact]
    public async Task Analyze_handles_mixed_batch()
    {
        var listings = new[]
        {
            Listing("2001", "PS5 Digital Edition", 300),
            Listing("2002", "Hülle für iPhone 15", 10),
            Listing("2003", "Suche iPhone 13", null, "Unknown"),
            Listing("2004", "Gartenstuhl Holz", 20),
            Listing("2005", "iPhone 13 128GB", 0, "GiveAway"),
        };

        var response = await _client.PostAsJsonAsync("/api/v1/listings/analyze", new { listings });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var statuses = json.RootElement.GetProperty("results").EnumerateArray()
            .ToDictionary(r => r.GetProperty("listingId").GetString()!, r => r.GetProperty("status").GetString());

        Assert.Equal("Analyzed", statuses["2001"]);
        Assert.Equal("NotApplicable", statuses["2002"]);
        Assert.Equal("NotApplicable", statuses["2003"]);
        Assert.Equal("NotIdentified", statuses["2004"]);
        Assert.Equal("NotApplicable", statuses["2005"]);
    }

    [Theory]
    [InlineData("""{"listings":[]}""")]
    [InlineData("""{"listings":[{"listingId":"a b","title":"x"}]}""")]
    [InlineData("""{"listings":[{"listingId":"1","title":""}]}""")]
    [InlineData("""{"listings":[{"listingId":"1","title":"iPhone","url":"https://evil.example.com/x"}]}""")]
    [InlineData("""{"listings":[{"listingId":"1","title":"iPhone","price":-5}]}""")]
    public async Task Analyze_rejects_invalid_input(string body)
    {
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await _client.PostAsync("/api/v1/listings/analyze", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Analyze_rejects_too_many_listings()
    {
        var listings = Enumerable.Range(0, 31).Select(i => Listing($"{3000 + i}", "iPhone 13")).ToArray();
        var response = await _client.PostAsJsonAsync("/api/v1/listings/analyze", new { listings });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Identify_returns_structured_product()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/products/identify", new { title = "Apple iPhone 15 Pro 256GB Titan Blau, Akku 89%, mit OVP" });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal("iPhone 15 Pro", json.RootElement.GetProperty("model").GetString());
        Assert.Equal(256, json.RootElement.GetProperty("storageGb").GetInt32());
        Assert.Equal(89, json.RootElement.GetProperty("batteryHealthPercent").GetInt32());
    }

    [Fact]
    public async Task Meta_lists_simulation_provider()
    {
        using var json = JsonDocument.Parse(await _client.GetStringAsync("/api/v1/meta"));
        var providers = json.RootElement.GetProperty("providers").EnumerateArray().ToArray();
        var simulation = providers.Single(p => p.GetProperty("name").GetString() == "Simulation");

        Assert.True(simulation.GetProperty("simulated").GetBoolean());
        Assert.True(simulation.GetProperty("enabled").GetBoolean());
        // Real sources are listed but disabled without credentials.
        Assert.Contains(providers, p => p.GetProperty("name").GetString() == "eBay" && !p.GetProperty("enabled").GetBoolean());
        Assert.True(json.RootElement.GetProperty("catalogProductCount").GetInt32() > 50);
    }

    [Fact]
    public async Task Meta_reports_local_product_recognition_when_ollama_is_configured()
    {
        using var client = factory
            .WithWebHostBuilder(builder => builder
                .UseSetting("MarketData:Mock:Enabled", "true")
                .UseSetting("Ai:Ollama:BaseUrl", "http://ollama.invalid:11434")
                .UseSetting("Ai:Ollama:Model", "qwen3.5:4b"))
            .CreateClient();

        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/v1/meta"));

        Assert.Equal("Ollama qwen3.5:4b", json.RootElement.GetProperty("productRecognition").GetString());
    }

    [Fact]
    public async Task Meta_omits_product_recognition_without_ai()
    {
        using var json = JsonDocument.Parse(await _client.GetStringAsync("/api/v1/meta"));

        Assert.False(json.RootElement.TryGetProperty("productRecognition", out _));
    }

    [Fact]
    public async Task Fake_ebay_api_values_products_outside_the_catalog_as_simulated()
    {
        using var client = factory
            .WithWebHostBuilder(builder => builder.UseSetting("EBAY_FAKE_API", "true"))
            .CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/listings/analyze", new { listings = new[] { Listing("3001", "Verkaufe Dyson V11 Absolute top Zustand", 250) } });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.True(json.RootElement.GetProperty("containsSimulatedData").GetBoolean());
        var result = json.RootElement.GetProperty("results")[0];
        Assert.Equal("Analyzed", result.GetProperty("status").GetString());
        Assert.True(result.GetProperty("isSimulated").GetBoolean());
        var valuation = result.GetProperty("valuation");
        Assert.True(valuation.GetProperty("estimatedMarketValue").GetDecimal() > 0);
        Assert.Equal("eBay-Simulation (simuliert)", valuation.GetProperty("dataSources")[0].GetString());
    }

    [Theory]
    [InlineData("Gaming-Laptop i5-12. Gen RTX 3050 16 GB RAM 15,6 Zoll 500 GB MSI", null)]
    [InlineData("MSI Katana GF66 i5-12450H RTX 3050 16GB RAM 512GB SSD", "Katana GF66")]
    public async Task Fake_ebay_values_laptops_by_their_components(string title, string? modelLine)
    {
        using var client = factory
            .WithWebHostBuilder(builder => builder.UseSetting("EBAY_FAKE_API", "true"))
            .CreateClient();

        var response = await client.PostAsJsonAsync("/api/v1/listings/analyze", new { listings = new[] { Listing("3002", title, 500) } });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var result = json.RootElement.GetProperty("results")[0];
        Assert.Equal("Analyzed", result.GetProperty("status").GetString());
        var product = result.GetProperty("product");
        Assert.Equal("MSI", product.GetProperty("manufacturer").GetString());
        Assert.Equal(modelLine ?? "Gaming-Laptop", product.GetProperty("model").GetString());
        var specs = product.GetProperty("specs");
        Assert.Equal("NVIDIA GeForce RTX 3050", specs.GetProperty("gpu").GetString());
        Assert.Equal(16, specs.GetProperty("ramGb").GetInt32());

        // A used i5/RTX 3050 gaming laptop is worth several hundred euros, not 70.
        Assert.InRange(result.GetProperty("valuation").GetProperty("estimatedMarketValue").GetDecimal(), 380m, 750m);
        var matches = result.GetProperty("valuation").GetProperty("comparableListings").EnumerateArray()
            .Select(c => c.TryGetProperty("match", out var match) ? match.GetString() : null)
            .ToList();
        Assert.Contains("Anderes Modell, ähnliche Konfiguration", matches);
        if (modelLine is not null)
        {
            Assert.Contains("Gleiches Modell, andere Konfiguration", matches);
        }
    }

    [Fact]
    public async Task OpenApi_document_is_available()
    {
        var document = await _client.GetStringAsync("/openapi/v1.json");
        Assert.Contains("/api/v1/listings/analyze", document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Responses_carry_security_headers()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Cors_is_closed_by_default()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/listings/analyze");
        request.Headers.Add("Origin", "https://evil.example.com");
        request.Headers.Add("Access-Control-Request-Method", "POST");

        var response = await _client.SendAsync(request);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Rate_limiting_rejects_excess_requests()
    {
        using var limited = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:PermitLimit", "2");
            builder.UseSetting("RateLimiting:Window", "00:01:00");
        });
        var client = limited.CreateClient();

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            codes.Add((await client.GetAsync("/api/v1/meta")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, codes[^1]);
    }
}
