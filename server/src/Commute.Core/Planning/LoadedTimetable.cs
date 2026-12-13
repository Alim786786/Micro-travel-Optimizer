using Commute.Core.Geocoding;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;

namespace Commute.Core.Planning;

/// <summary>Everything kept in memory for one GTFS feed, so that it is swapped for the next one as a whole.</summary>
/// <param name="Live">Current delays, or null while there are none. Only for this <paramref name="Router"/>.</param>
/// <param name="Alerts">The TTC's service alerts, or null when they aren't known.</param>
public sealed record LoadedTimetable(
    int FeedId, RaptorRouter Router, TransitPlaces Places, LiveTimetable? Live = null, AlertIndex? Alerts = null);

/// <summary>Knows the lines that trips follow on the map.</summary>
public interface IShapeSource
{
    /// <returns>The shapes that were found, by ID. Rides without one are drawn from stop to stop.</returns>
    Task<IReadOnlyDictionary<string, IReadOnlyList<GeoPoint>>> GetShapesAsync(
        int feedId, IReadOnlyCollection<string> shapeIds, CancellationToken cancellationToken);
}
