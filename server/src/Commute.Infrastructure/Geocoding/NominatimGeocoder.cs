using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Commute.Core.Geocoding;
using Commute.Core.Transit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commute.Infrastructure.Geocoding;

/// <summary>Asks Nominatim every time. Use it through <see cref="CachedGeocoder"/>.</summary>
internal sealed class NominatimGeocoder(
    IHttpClientFactory httpClientFactory,
    IOptions<NominatimOptions> options,
    TimeProvider timeProvider,
    ILogger<NominatimGeocoder> logger) : IGeocoder
{
    public const string HttpClientName = "nominatim";

    /// <summary>The most it returns. A chain can have this many shops, and the best one to visit isn't always near the top.</summary>
    private const int MaxResults = 40;

    private readonly Cooldown _cooldown = new(timeProvider, TimeSpan.FromSeconds(30));

    public async Task<GeocodeResult> FindAsync(string text, CancellationToken cancellationToken)
    {
        if (options.Value.BaseUrl.Length == 0 || options.Value.Contact.Length == 0 || _cooldown.IsActive)
        {
            return GeocodeResult.Unavailable;
        }

        var query = string.Create(
            CultureInfo.InvariantCulture,
            $"search?format=jsonv2&addressdetails=1&limit={MaxResults}&countrycodes=ca&bounded=1&viewbox={options.Value.ViewBox}&q={Uri.EscapeDataString(text)}");
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            var results = await client.GetFromJsonAsync<SearchResult[]>(query, cancellationToken) ?? [];
            return new GeocodeResult(IsAvailable: true, [.. SelectMatches(text, results).Select(ToPlace).OfType<KnownPlace>()]);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Without the text: it can be someone's home address
            logger.LogWarning("The address search failed: {Error}", exception.Message);
            _cooldown.Start();
            return GeocodeResult.Unavailable;
        }
    }

    private static IReadOnlyList<SearchResult> SelectMatches(string text, SearchResult[] results)
    {
        var name = PlaceName.Normalize(text);
        SearchResult[] named = [.. results.Where(result =>
            $" {PlaceName.Normalize(result.Name ?? "")} ".Contains($" {name} ", StringComparison.Ordinal))];

        // When the text is an address, only that address will do
        if (StreetAddress.TryParse(text) is { } address)
        {
            return [.. results.Where(result => address.Matches(result.Address?.HouseNumber, result.Address?.Road)), .. named];
        }

        // Nominatim also finds places by what they used to be called. Those only count if nothing has the name today
        return named.Length > 0 ? named : results;
    }

    private static KnownPlace? ToPlace(SearchResult result)
    {
        if (!double.TryParse(result.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(result.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            return null;
        }

        var street = string.Join(' ', new[] { result.Address?.HouseNumber, result.Address?.Road }.Where(part => !string.IsNullOrEmpty(part)));
        string[] parts = [.. new[] { result.Name, street }.Where(part => !string.IsNullOrEmpty(part)).Distinct().OfType<string>()];
        return new KnownPlace(parts.Length > 0 ? string.Join(", ", parts) : result.DisplayName, new GeoPoint(lat, lon));
    }

    private sealed record SearchResult(
        [property: JsonPropertyName("lat")] string Lat,
        [property: JsonPropertyName("lon")] string Lon,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("display_name")] string DisplayName,
        [property: JsonPropertyName("address")] Address? Address);

    private sealed record Address(
        [property: JsonPropertyName("house_number")] string? HouseNumber,
        [property: JsonPropertyName("road")] string? Road);
}
