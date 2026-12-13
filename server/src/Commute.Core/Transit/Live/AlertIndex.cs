namespace Commute.Core.Transit.Live;

/// <summary>Finds the alerts for a ride. Make one for each timetable and each new version of the alerts.</summary>
public sealed class AlertIndex
{
    private readonly Timetable _timetable;
    private readonly List<Entry> _entries;

    /// <param name="WholeRoutes">Routes that are affected everywhere.</param>
    /// <param name="Stops">Per affected route, or "" for any route, the affected stops.</param>
    /// <param name="Sections">Those of these routes where the stops are a part of the line.</param>
    private sealed record Entry(
        ServiceAlert Alert, HashSet<string> WholeRoutes, Dictionary<string, HashSet<int>> Stops, HashSet<string> Sections);

    public AlertIndex(Timetable timetable, IEnumerable<ServiceAlert> alerts)
    {
        _timetable = timetable;
        var stopIndexes = new Dictionary<string, int>();
        for (var stop = 0; stop < timetable.Stops.Length; stop++)
        {
            stopIndexes.Add(timetable.Stops[stop].Id, stop);
        }

        // The TTC doesn't list every platform. On 2026-12-13 it left out one that trains leave Kennedy from
        var stations = Enumerable.Range(0, timetable.Stops.Length).ToLookup(stop => timetable.Stops[stop].StationId);
        _entries = [.. alerts.OrderBy(alert => alert.Effect).Select(alert => CreateEntry(alert, stopIndexes, stations))];
        FindSections();
    }

    public int Count => _entries.Count;

    /// <returns>The alerts that this ride runs into, the worst first, without saying the same thing twice.</returns>
    public IReadOnlyList<ServiceAlert> Find(RideLeg ride)
    {
        var pattern = _timetable.Patterns[ride.Path.Pattern];
        var stops = _timetable.PatternStops.AsSpan(
            pattern.FirstStop + ride.Path.BoardPosition, ride.Path.AlightPosition - ride.Path.BoardPosition + 1);
        var found = new List<ServiceAlert>();
        foreach (var entry in _entries)
        {
            if (Applies(entry, ride, stops) && !found.Exists(alert => alert.Text == entry.Alert.Text))
            {
                found.Add(entry.Alert);
            }
        }

        return found;
    }

    private static bool Applies(Entry entry, RideLeg ride, ReadOnlySpan<int> stops)
    {
        if (entry.Alert.Periods.Count > 0 && !entry.Alert.Periods.Any(period => period.Overlaps(ride.DepartAt, ride.ArriveAt)))
        {
            return false;
        }

        var route = ride.Route.Id;
        return entry.WholeRoutes.Contains(route)
            || (entry.Stops.TryGetValue(route, out var onRoute) && IsAffected(stops, onRoute, entry.Sections.Contains(route)))
            || (entry.Stops.TryGetValue("", out var anywhere) && IsAffected(stops, anywhere, isSection: false));
    }

    /// <param name="stops">Where the ride stops, from where you get on to where you get off.</param>
    /// <param name="isSection">
    /// "No service between Warden and Kennedy" names both, but trains still go to Warden. So the ride has to pass two
    /// of the stops. Otherwise it's about the stops themselves, and passing one does no harm.
    /// </param>
    private static bool IsAffected(ReadOnlySpan<int> stops, HashSet<int> affected, bool isSection)
    {
        if (!isSection)
        {
            return affected.Contains(stops[0]) || affected.Contains(stops[^1]);
        }

        var count = 0;
        foreach (var stop in stops)
        {
            count += affected.Contains(stop) ? 1 : 0;
        }

        return count >= 2;
    }

    private Entry CreateEntry(ServiceAlert alert, Dictionary<string, int> stopIndexes, ILookup<string?, int> stations)
    {
        var entry = new Entry(alert, [], [], []);
        foreach (var place in alert.Places)
        {
            if (place.StopId is null)
            {
                if (place.RouteId is { } whole)
                {
                    entry.WholeRoutes.Add(whole);
                }
            }
            else if (stopIndexes.TryGetValue(place.StopId, out var stop))
            {
                var route = place.RouteId ?? "";
                var stops = entry.Stops.TryGetValue(route, out var existing) ? existing : entry.Stops[route] = [];
                stops.Add(stop);

                // Not for an alert about a stop of any route, which can mean a single bus bay
                if (place.RouteId is not null && _timetable.Stops[stop].StationId is { } station)
                {
                    stops.UnionWith(stations[station]);
                }
            }
        }

        return entry;
    }

    /// <summary>
    /// The stops are a part of the line if any trip calls at two of them. A single station has two as well, one for
    /// each direction, but no trip calls at both.
    /// </summary>
    private void FindSections()
    {
        var wanted = _entries.SelectMany(entry => entry.Stops.Keys).Where(route => route.Length > 0).ToHashSet();
        if (wanted.Count == 0)
        {
            return;
        }

        var patterns = new HashSet<(string Route, int Pattern)>();
        for (var trip = 0; trip < _timetable.Trips.Length; trip++)
        {
            if (wanted.Contains(_timetable.Trips[trip].Route.Id))
            {
                patterns.Add((_timetable.Trips[trip].Route.Id, _timetable.TripPatterns[trip]));
            }
        }

        foreach (var (route, index) in patterns)
        {
            var pattern = _timetable.Patterns[index];
            var stops = _timetable.PatternStops.AsSpan(pattern.FirstStop, pattern.StopCount);
            foreach (var entry in _entries)
            {
                if (entry.Stops.TryGetValue(route, out var affected) && IsAffected(stops, affected, isSection: true))
                {
                    entry.Sections.Add(route);
                }
            }
        }
    }
}
