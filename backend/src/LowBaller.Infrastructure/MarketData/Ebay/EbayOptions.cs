namespace LowBaller.Infrastructure.MarketData.Ebay;

/// <summary>
/// Credentials and settings for the official eBay Browse API (developer.ebay.com, "Production" keyset).
/// Read from configuration (<c>MarketData__Ebay__ClientId</c>) or the environment variables
/// <c>EBAY_CLIENT_ID</c> and <c>EBAY_CLIENT_SECRET</c>. Server side only.
/// </summary>
public sealed class EbayOptions
{
    public const string SectionName = "MarketData:Ebay";

    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    /// <summary>eBay marketplace. EBAY_DE searches ebay.de.</summary>
    public string MarketplaceId { get; set; } = "EBAY_DE";

    /// <summary>Use the eBay sandbox instead of production (sandbox has almost no real listings).</summary>
    public bool UseSandbox { get; set; }

    /// <summary>Number of results per search (eBay maximum: 200).</summary>
    public int ResultLimit { get; set; } = 50;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    internal string ApiBaseUrl => UseSandbox ? "https://api.sandbox.ebay.com" : "https://api.ebay.com";
}
