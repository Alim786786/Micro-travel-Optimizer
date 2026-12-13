namespace Commute.Infrastructure.Geocoding;

/// <summary>
/// OpenStreetMap's free geocoder. Its usage policy applies (https://operations.osmfoundation.org/policies/nominatim/):
/// at most one request per second for the whole application, a User-Agent that says who to contact, and cached results.
/// </summary>
public sealed class NominatimOptions
{
    public const string SectionName = "Nominatim";

    /// <summary>Empty turns the address search off.</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>A public page about the application, sent in the User-Agent. Required by the policy.</summary>
    public string Contact { get; set; } = "";

    /// <summary>Only change this for a Nominatim server of your own.</summary>
    public TimeSpan MinInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>For one search, including the wait for its turn and any retry.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(6);

    /// <summary>West, north, east, south: the area the TTC serves.</summary>
    public string ViewBox { get; set; } = "-79.65,43.93,-79.10,43.57";

    public TimeSpan KeepFound { get; set; } = TimeSpan.FromDays(180);
    public TimeSpan KeepNotFound { get; set; } = TimeSpan.FromDays(7);
}
