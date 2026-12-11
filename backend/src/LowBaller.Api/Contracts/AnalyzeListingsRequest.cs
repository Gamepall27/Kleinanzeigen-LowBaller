using System.Globalization;
using LowBaller.Domain.Listings;

namespace LowBaller.Api.Contracts;

/// <summary>A batch of listings extracted by the browser extension.</summary>
public sealed record AnalyzeListingsRequest
{
    public const int MaxListings = 30;

    public IReadOnlyList<ListingDto>? Listings { get; init; }
}

/// <summary>One listing as extracted from the Kleinanzeigen page. All text is untrusted.</summary>
public sealed record ListingDto
{
    public string? ListingId { get; init; }
    public string? Url { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public decimal? Price { get; init; }

    /// <summary>Fixed, Negotiable, GiveAway, OnRequest or Unknown.</summary>
    public string? PriceKind { get; init; }

    public string? Category { get; init; }
    public string? Condition { get; init; }

    /// <summary>ISO date (yyyy-MM-dd) if known.</summary>
    public string? PostedAt { get; init; }

    public bool IsWantedAd { get; init; }
    public bool IsCommercialSeller { get; init; }
    public IReadOnlyDictionary<string, string>? Attributes { get; init; }
}

public static class ListingDtoMapper
{
    public const int MaxTitleLength = 300;
    public const int MaxDescriptionLength = 10_000;
    public const int MaxAttributes = 40;

    public static Dictionary<string, string[]> Validate(AnalyzeListingsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>();
        if (request.Listings is null || request.Listings.Count == 0)
        {
            errors["listings"] = ["At least one listing is required."];
            return errors;
        }

        if (request.Listings.Count > AnalyzeListingsRequest.MaxListings)
        {
            errors["listings"] = [$"At most {AnalyzeListingsRequest.MaxListings} listings per request."];
            return errors;
        }

        for (var i = 0; i < request.Listings.Count; i++)
        {
            foreach (var (field, message) in ValidateListing(request.Listings[i]))
            {
                errors[$"listings[{i}].{field}"] = [message];
            }
        }

        return errors;
    }

    public static IEnumerable<(string Field, string Message)> ValidateListing(ListingDto listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (string.IsNullOrWhiteSpace(listing.ListingId) || listing.ListingId.Length > 40 || !listing.ListingId.All(char.IsAsciiLetterOrDigit))
        {
            yield return ("listingId", "Required, alphanumeric, max. 40 characters.");
        }

        if (string.IsNullOrWhiteSpace(listing.Title) || listing.Title.Length > MaxTitleLength)
        {
            yield return ("title", $"Required, max. {MaxTitleLength} characters.");
        }

        if (listing.Description is { Length: > MaxDescriptionLength })
        {
            yield return ("description", $"Max. {MaxDescriptionLength} characters.");
        }

        if (listing.Price is < 0 or > 1_000_000)
        {
            yield return ("price", "Must be between 0 and 1,000,000.");
        }

        if (listing.PriceKind is not null && !Enum.TryParse<ListingPriceKind>(listing.PriceKind, ignoreCase: true, out _))
        {
            yield return ("priceKind", "Unknown price kind.");
        }

        if (listing.Url is not null && (!Uri.TryCreate(listing.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !(uri.Host == "kleinanzeigen.de" || uri.Host.EndsWith(".kleinanzeigen.de", StringComparison.OrdinalIgnoreCase))))
        {
            yield return ("url", "Must be an https URL on kleinanzeigen.de.");
        }

        if (listing.PostedAt is not null && !DateOnly.TryParseExact(listing.PostedAt, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            yield return ("postedAt", "Expected format yyyy-MM-dd.");
        }

        if (listing.Attributes is { } attributes && (attributes.Count > MaxAttributes
            || attributes.Any(pair => pair.Key.Length > 80 || (pair.Value?.Length ?? 0) > 300)))
        {
            yield return ("attributes", $"Max. {MaxAttributes} entries, keys ≤ 80 and values ≤ 300 characters.");
        }

        foreach (var (field, value) in new[] { ("category", listing.Category), ("condition", listing.Condition) })
        {
            if (value is { Length: > 200 })
            {
                yield return (field, "Max. 200 characters.");
            }
        }
    }

    public static ListingSnapshot ToSnapshot(ListingDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return new ListingSnapshot
        {
            ListingId = dto.ListingId!,
            Url = dto.Url,
            Title = dto.Title!.Trim(),
            Description = dto.Description,
            Price = dto.Price,
            PriceKind = Enum.TryParse<ListingPriceKind>(dto.PriceKind, ignoreCase: true, out var kind) ? kind : ListingPriceKind.Unknown,
            Category = dto.Category,
            Condition = dto.Condition,
            PostedAt = DateOnly.TryParseExact(dto.PostedAt, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
            IsWantedAd = dto.IsWantedAd,
            IsCommercialSeller = dto.IsCommercialSeller,
            Attributes = dto.Attributes?
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value is not null)
                .ToDictionary(pair => pair.Key.Trim(), pair => pair.Value.Trim(), StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, string>(),
        };
    }
}
