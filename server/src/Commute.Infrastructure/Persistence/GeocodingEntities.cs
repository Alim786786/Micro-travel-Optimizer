namespace Commute.Infrastructure.Persistence;

/// <summary>An answer of the geocoder. Queries can be people's addresses, so treat this table as private.</summary>
public sealed class GeocodingLookup
{
    /// <summary>Lower case, with single spaces.</summary>
    public required string Query { get; set; }

    /// <summary>A JSON array of <see cref="Core.Geocoding.KnownPlace"/>, empty when nothing was found.</summary>
    public required string Places { get; set; }
    public DateTimeOffset LookedUpAt { get; set; }
}
