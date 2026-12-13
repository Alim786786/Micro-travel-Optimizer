using Commute.Core.Contracts;
using Commute.Core.Transit;

namespace Commute.Core.Geocoding;

/// <param name="Address">What was found, when that differs from what the user typed.</param>
public sealed record LocatedPlace(GeoPoint Location, string? Address);

/// <summary>
/// Gives the places of a request coordinates: those in the request, then TTC names, then the geocoder. A place that
/// isn't found stays without, and gets a note. It is never put somewhere else.
/// </summary>
public sealed class PlaceLocator(IGeocoder geocoder)
{
    /// <summary>Results this close together are the same place, such as a school's building and its grounds.</summary>
    private const double SamePlaceMeters = 500;

    /// <returns>For each place its location, or null, and notes for the user.</returns>
    public async Task<(LocatedPlace?[] Places, List<string> Notes)> LocateAsync(
        IReadOnlyList<StopRef> places, TransitPlaces? transitPlaces, CancellationToken cancellationToken)
    {
        var located = new LocatedPlace?[places.Count];
        var ambiguous = new List<(int Index, IReadOnlyList<KnownPlace> Matches)>();
        var notes = new List<string>();

        // One after the other, because the geocoder answers one request at a time anyway
        for (var i = 0; i < places.Count; i++)
        {
            var place = places[i];
            if (place is { Lat: { } lat, Lon: { } lon })
            {
                located[i] = new LocatedPlace(new GeoPoint(lat, lon), place.Address);
                continue;
            }

            var text = string.IsNullOrWhiteSpace(place.Address) ? place.Name : place.Address;
            var matches = transitPlaces?.Find(text) ?? [];
            if (matches.Count == 0)
            {
                var result = await geocoder.FindAsync(PlaceName.Clean(text), cancellationToken);
                matches = result.Places;
                if (matches.Count == 0)
                {
                    notes.Add(result.IsAvailable
                        ? $"Couldn't locate {place.Name} in Toronto. Try an address or an intersection"
                        : $"Couldn't look up {place.Name}, because the address search isn't available right now");
                    continue;
                }
            }

            if (matches.All(match => Walking.DistanceMeters(match.Location, matches[0].Location) <= SamePlaceMeters))
            {
                located[i] = new LocatedPlace(matches[0].Location, matches[0].Label);
            }
            else
            {
                ambiguous.Add((i, matches));
            }
        }

        foreach (var (index, matches) in ambiguous)
        {
            var others = located.OfType<LocatedPlace>().ToList();
            var best = matches.MinBy(match => others.Sum(other => Walking.DistanceMeters(match.Location, other.Location)))!;
            located[index] = new LocatedPlace(best.Location, best.Label);
            notes.Add($"Found {matches.Count} places for {places[index].Name}. The plan uses {best.Label}"
                + (others.Count > 0 ? ", the closest to your other stops" : ""));
        }

        return (located, notes);
    }
}
