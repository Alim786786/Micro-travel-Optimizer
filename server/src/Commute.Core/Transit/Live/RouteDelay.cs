namespace Commute.Core.Transit.Live;

/// <summary>How the trips of a route were doing at one moment.</summary>
/// <param name="Trips">On the road, with a current prediction.</param>
/// <param name="AverageDelay">Negative when they were early on average.</param>
/// <param name="OnTime">How many of them were on time.</param>
public sealed record RouteDelay(string RouteId, int Trips, TimeSpan AverageDelay, int OnTime)
{
    /// <summary>From 1 minute early to 5 minutes late is on time.</summary>
    private const int MaxSecondsEarly = 60;
    private const int MaxSecondsLate = 300;

    /// <summary>Counts each trip by the delay at its next stop.</summary>
    public static IReadOnlyList<RouteDelay> Summarize(Timetable timetable, IEnumerable<TripDelay> trips) =>
    [
        .. trips
            .Select(trip => (Trip: trip, NextStop: Array.IndexOf(trip.IsLive, true)))

            // Before a trip leaves its first stop it's nearly always predicted to be on time, which says nothing yet
            .Where(next => next.NextStop > 0)
            .Select(next => (
                Route: timetable.TripIndexes.TryGetValue(next.Trip.TripId, out var trip) ? timetable.Trips[trip].Route.Id : null,
                Delay: next.Trip.Delays[next.NextStop]))
            .Where(next => next.Route is not null)
            .GroupBy(next => next.Route!, next => next.Delay)
            .Select(route => new RouteDelay(
                route.Key,
                route.Count(),
                TimeSpan.FromSeconds(Math.Round(route.Average())),
                route.Count(delay => delay is >= -MaxSecondsEarly and <= MaxSecondsLate)))
            .OrderBy(route => route.RouteId, StringComparer.Ordinal),
    ];
}
