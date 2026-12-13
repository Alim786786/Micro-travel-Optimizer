using System.Text.RegularExpressions;
using Commute.Core.Transit;

namespace Commute.Core.Geocoding;

/// <summary>
/// The stations, intersections and other places that the TTC has named stops after. Only whole names match:
/// "285 Yonge St" is an address, not a stop on Yonge Street.
/// </summary>
public sealed partial class TransitPlaces
{
    /// <summary>Stops on the corners of one intersection are closer together than this.</summary>
    private const double SamePlaceMeters = 300;

    private readonly Dictionary<string, KnownPlace> _stations = [];
    private readonly Dictionary<string, KnownPlace[]> _named;
    private readonly Dictionary<(string, string), KnownPlace[]> _intersections;

    /// <param name="stations">Names as in the feed: "Donlands", without "Station".</param>
    /// <param name="stops">For example "Donlands Ave at Cosburn Ave South Side".</param>
    public TransitPlaces(IEnumerable<KnownPlace> stations, IEnumerable<KnownPlace> stops)
    {
        foreach (var station in stations)
        {
            var key = StationKey(station.Label);
            _stations.TryAdd(key, station with { Label = $"{StationSuffix().Replace(station.Label, "")} Station" });
        }

        var named = new List<(string Key, KnownPlace Place)>();
        var intersections = new List<((string, string) Key, KnownPlace Place)>();
        foreach (var stop in stops)
        {
            // The feed has stops at addresses too, but people who type an address mean the building
            var name = StopDetails().Replace(stop.Label, "").Trim();
            if (name.Length == 0 || AddressStop().IsMatch(name))
            {
                continue;
            }

            var place = stop with { Label = name };
            if (name.Split(" at ") is [var street, var crossStreet])
            {
                intersections.Add((IntersectionKey(street, crossStreet), place));
            }
            else
            {
                named.Add((PlaceName.Normalize(name), place));
            }
        }

        _named = GroupByPlace(named);
        _intersections = GroupByPlace(intersections);
    }

    /// <returns>Usually one place. Several when two streets meet more than once, and none when the name is unknown.</returns>
    public IReadOnlyList<KnownPlace> Find(string text)
    {
        var name = PlaceName.Clean(text);
        if (name.Length == 0 || char.IsDigit(name[0]))
        {
            return [];
        }

        if (_stations.TryGetValue(StationKey(name), out var station))
        {
            return [station];
        }

        if (_named.TryGetValue(PlaceName.Normalize(name), out var places))
        {
            return places;
        }

        return IntersectionSeparator().Split(name) is [var street, var crossStreet]
            && _intersections.TryGetValue(IntersectionKey(street, crossStreet), out var corners) ? corners : [];
    }

    private static string StationKey(string name) => PlaceName.Normalize(StationSuffix().Replace(name, ""));

    private static (string, string) IntersectionKey(string street, string crossStreet)
    {
        var (a, b) = (PlaceName.StreetName(street), PlaceName.StreetName(crossStreet));
        return string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
    }

    private static Dictionary<TKey, KnownPlace[]> GroupByPlace<TKey>(IEnumerable<(TKey Key, KnownPlace Place)> stops) where TKey : notnull
    {
        var result = new Dictionary<TKey, KnownPlace[]>();
        foreach (var group in stops.GroupBy(stop => stop.Key, stop => stop.Place))
        {
            var places = new List<List<KnownPlace>>();
            foreach (var stop in group)
            {
                var near = places.Find(place => Walking.DistanceMeters(place[0].Location, stop.Location) <= SamePlaceMeters);
                if (near is null)
                {
                    places.Add([stop]);
                }
                else
                {
                    near.Add(stop);
                }
            }

            // Biggest first. The average of the corners is the middle of the intersection
            result.Add(group.Key, [.. places.OrderByDescending(place => place.Count).Select(place => new KnownPlace(
                place[0].Label, new GeoPoint(place.Average(stop => stop.Location.Lat), place.Average(stop => stop.Location.Lon))))]);
        }

        return result;
    }

    [GeneratedRegex(@"\s+(subway\s+)?(station|stn)$|\s+subway$", RegexOptions.IgnoreCase)]
    private static partial Regex StationSuffix();

    /// <summary>"(North)", "South Side" and everything after " - ", which are about the stop and not the place.</summary>
    [GeneratedRegex(@"\s+-\s.*$|\s*\([^)]*\)?|\s+(north|south|east|west)\s+side\b", RegexOptions.IgnoreCase)]
    private static partial Regex StopDetails();

    [GeneratedRegex(@"^(\d|opp(osite)?\b)", RegexOptions.IgnoreCase)]
    private static partial Regex AddressStop();

    [GeneratedRegex(@"\s+(?:and|at)\s+|\s*[&@/]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex IntersectionSeparator();
}
