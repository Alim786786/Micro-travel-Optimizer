using System.Collections.Concurrent;
using Commute.Core.Transit.Live;

namespace Commute.Core.Transit;

public sealed record RaptorOptions
{
    /// <summary>The number of RAPTOR rounds: each round adds one ride.</summary>
    public int MaxRides { get; init; } = 5;

    /// <summary>How far, in a straight line, to walk to the first stop and from the last one.</summary>
    public double MaxAccessMeters { get; init; } = 800;

    /// <summary>
    /// How far, in a straight line, walking the whole way is an option. Without a limit, hours of walking would be
    /// returned next to every journey with a transfer, because it needs none.
    /// </summary>
    public double MaxWalkOnlyMeters { get; init; } = 2000;

    /// <summary>Journeys must arrive within this time. Long enough to wait for the first trip of the morning.</summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromHours(12);
}

/// <summary>
/// Finds the fastest journeys with RAPTOR (Delling, Pajor and Werneck, "Round-Based Public Transit Routing").
/// Round k finds the earliest arrival at every stop using at most k rides, by riding each pattern once from the
/// first stop that improved in round k - 1. Safe to use from several threads at once.
/// </summary>
/// <remarks>
/// <para>
/// One thing differs from the paper. It assumes that footpaths chain (if A-B and B-C exist, so does A-C). Ours stop
/// at 400 m, so they don't, and only one is allowed between two rides. Each stop therefore has two times per round:
/// when a ride gets there, and when one can board there after a ride or a walk. Only the first may be followed by a
/// walk. With a single time, walking to a stop would hide a slightly later ride to it, and with that every journey
/// that rides there and then walks on.
/// </para>
/// <para>Arriving at the moment a trip leaves is early enough to board it: there is no minimum time for changing.</para>
/// </remarks>
public sealed class RaptorRouter(Timetable timetable, RaptorOptions? options = null)
{
    private readonly RaptorOptions _options = options ?? new RaptorOptions();
    private readonly ConcurrentBag<Workspace> _workspaces = [];
    private readonly ConcurrentDictionary<DateOnly, ServiceWindow> _windows = new();
    private readonly ConcurrentDictionary<string, ServiceWindow> _windowsByKey = new();

    public Timetable Timetable => timetable;

    /// <summary>
    /// The journeys for which no other arrives as early with as few transfers, fastest first. Empty when there is
    /// no way to get there in time.
    /// </summary>
    /// <param name="live">Current delays, made for this router. Null for the published times.</param>
    public IReadOnlyList<Journey> FindJourneys(GeoPoint from, GeoPoint to, DateTimeOffset departAt, LiveTimetable? live = null)
    {
        var date = timetable.ToLocalDate(departAt);
        if (live?.GetDay(date) is { } day)
        {
            return FindJourneys(from, to, departAt, day.Window, day.Times);
        }

        var window = GetWindow(date);
        return FindJourneys(from, to, departAt, window, new ScheduledTimes(timetable, window));
    }

    /// <param name="window">Must be for the date of <paramref name="departAt"/>, and built for <paramref name="times"/>.</param>
    internal IReadOnlyList<Journey> FindJourneys<TTimes>(
        GeoPoint from, GeoPoint to, DateTimeOffset departAt, ServiceWindow window, TTimes times)
        where TTimes : struct, ITripTimes
    {
        if (!_workspaces.TryTake(out var workspace))
        {
            workspace = new Workspace(timetable.Stops.Length, _options.MaxRides);
        }

        var dayStart = timetable.DayStart(timetable.ToLocalDate(departAt));
        var departure = (int)(departAt - dayStart).TotalSeconds;
        var walkMeters = Walking.DistanceMeters(from.Lat, from.Lon, to.Lat, to.Lon);
        var walkSeconds = Walking.EstimateSeconds(walkMeters);
        var canWalk = walkMeters <= _options.MaxWalkOnlyMeters;

        // Only arrivals before this are still useful
        var limit = departure + (int)_options.MaxDuration.TotalSeconds + 1;
        if (canWalk)
        {
            limit = Math.Min(limit, departure + walkSeconds);
        }

        workspace.Reset(window.Runs.Length);
        foreach (var (stop, seconds) in StopsNear(from))
        {
            workspace.SetAccess(stop, departure + seconds);
        }

        foreach (var (stop, seconds) in StopsNear(to))
        {
            workspace.SetEgress(stop, seconds);
        }

        Search(workspace, window, times, limit);

        var journeys = new List<Journey>();
        var builder = new JourneyBuilder(timetable, from, to, dayStart, departure);
        for (var round = _options.MaxRides; round > 0; round--)
        {
            if (workspace.Targets[round] >= 0)
            {
                journeys.Add(BuildJourney(workspace, window, times, round, builder));
            }
        }

        // Any ride found is faster than walking, so one without transfers beats it on both counts
        if (canWalk && workspace.Targets[1] < 0)
        {
            journeys.Add(builder.WalkOnly(walkSeconds));
        }

        // Not after an exception, which could leave it half used
        _workspaces.Add(workspace);
        return journeys;
    }

    internal ServiceWindow GetWindow(DateOnly date) => _windows.GetOrAdd(
        date, d => _windowsByKey.GetOrAdd(ServiceWindow.GetKey(timetable, d), _ => ServiceWindow.Create(timetable, d)));

    private void Search<TTimes>(Workspace workspace, ServiceWindow window, TTimes times, int limit)
        where TTimes : struct, ITripTimes
    {
        for (var round = 1; round <= _options.MaxRides && workspace.Marked.Count > 0; round++)
        {
            workspace.StartRound(round);
            QueueRuns(workspace, window, round, limit);
            foreach (var run in workspace.QueuedRuns)
            {
                limit = Ride(workspace, window, times, round, run, limit);
            }

            Walk(workspace, round, limit);
        }
    }

    /// <summary>Queues every run that can be boarded at a marked stop, with the first such stop.</summary>
    private static void QueueRuns(Workspace workspace, ServiceWindow window, int round, int limit)
    {
        var readyTimes = workspace.ReadyTimes(round - 1);
        foreach (var stop in workspace.Marked)
        {
            var ready = readyTimes[stop];
            var end = window.FirstBoarding[stop + 1];
            for (var i = window.FirstBoarding[stop]; i < end; i++)
            {
                var run = window.BoardingRuns[i];
                if (window.Runs[run].LastArrival >= ready && window.Runs[run].FirstDeparture < limit)
                {
                    workspace.Queue(run, window.BoardingPositions[i]);
                }
            }
        }

        workspace.Marked.Clear();
    }

    /// <summary>
    /// Rides a run from its first marked stop, changing to an earlier trip wherever one can be caught, and records
    /// every stop it reaches sooner than any ride before.
    /// </summary>
    /// <returns>The limit, which is lower if the destination was reached.</returns>
    private int Ride<TTimes>(Workspace workspace, ServiceWindow window, TTimes times, int round, int runIndex, int limit)
        where TTimes : struct, ITripTimes
    {
        var run = window.Runs[runIndex];
        var pattern = timetable.Patterns[run.Pattern];
        var stops = timetable.PatternStops.AsSpan(pattern.FirstStop, pattern.StopCount);
        var uses = timetable.PatternStopUses.AsSpan(pattern.FirstStop, pattern.StopCount);
        var trips = window.RunTrips.AsSpan(run.FirstTrip, run.TripCount);
        var readyTimes = workspace.ReadyTimes(round - 1);
        var rideTimes = workspace.RideTimes(round);

        // The trip we are on, as an index into trips; trips.Length means none yet
        var current = trips.Length;
        var currentStopTime = 0;
        var boardedAt = 0;

        for (var position = workspace.TakeQueuedPosition(runIndex); position < stops.Length; position++)
        {
            var stop = stops[position];
            if (current < trips.Length && (uses[position] & StopUse.Alight) != 0)
            {
                var arrival = times.Arrival(currentStopTime + position, run.Day);
                if (arrival < rideTimes[stop] && arrival < limit)
                {
                    workspace.SetRide(round, stop, arrival, new Ride(runIndex, trips[current], boardedAt, position));
                    if (arrival + workspace.EgressSeconds[stop] < limit)
                    {
                        limit = arrival + workspace.EgressSeconds[stop];
                        workspace.Targets[round] = stop;
                    }
                }
            }

            if ((uses[position] & StopUse.Board) != 0
                && readyTimes[stop] < limit
                && (current == trips.Length || readyTimes[stop] <= times.Departure(currentStopTime + position, run.Day)))
            {
                var earliest = EarliestTrip(trips[..current], position, readyTimes[stop], times, run.Day);
                if (earliest < current)
                {
                    current = earliest;
                    currentStopTime = timetable.TripFirstStopTime[trips[current]];
                    boardedAt = position;
                }
            }
        }

        return limit;
    }

    /// <summary>The first trip that leaves at or after <paramref name="ready"/>, or the number of trips if none does.</summary>
    private int EarliestTrip<TTimes>(ReadOnlySpan<int> trips, int position, int ready, TTimes times, int day)
        where TTimes : struct, ITripTimes
    {
        // Usually the answer is "none": we are already on the earliest one
        if (trips.IsEmpty || times.Departure(timetable.TripFirstStopTime[trips[^1]] + position, day) < ready)
        {
            return trips.Length;
        }

        var (low, high) = (0, trips.Length - 1);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (times.Departure(timetable.TripFirstStopTime[trips[middle]] + position, day) < ready)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>Makes the stops reached by a ride in this round, and those a walk away from them, ready for boarding.</summary>
    private void Walk(Workspace workspace, int round, int limit)
    {
        var rideTimes = workspace.RideTimes(round);
        foreach (var stop in workspace.Ridden)
        {
            var arrival = rideTimes[stop];
            workspace.ImproveReady(round, stop, arrival, from: stop);

            var end = timetable.FirstFootpath[stop + 1];
            for (var i = timetable.FirstFootpath[stop]; i < end; i++)
            {
                var ready = arrival + timetable.FootpathSeconds[i];
                if (ready < limit)
                {
                    workspace.ImproveReady(round, timetable.FootpathStops[i], ready, from: stop);
                }
            }
        }
    }

    /// <summary>Follows the journey back from the stop where it leaves the last ride.</summary>
    private Journey BuildJourney<TTimes>(Workspace workspace, ServiceWindow window, TTimes times, int round, JourneyBuilder builder)
        where TTimes : struct, ITripTimes
    {
        var stop = workspace.Targets[round];
        builder.AddEgress(stop, workspace.RideTimes(round)[stop], workspace.EgressSeconds[stop]);
        while (true)
        {
            var ride = workspace.GetRide(round, stop);
            var run = window.Runs[ride.Run];
            var stopTime = timetable.TripFirstStopTime[ride.Trip];
            var boardStop = timetable.PatternStops[timetable.Patterns[run.Pattern].FirstStop + ride.BoardPosition];
            var boardStopTime = stopTime + ride.BoardPosition;
            var boardAt = times.Departure(boardStopTime, run.Day);
            var scheduled = timetable.Departures[boardStopTime] + window.DayOffsets[run.Day];
            var timing = new RideTiming(times.IsLive(boardStopTime, run.Day), TimeSpan.FromSeconds(boardAt - scheduled));
            var trip = timetable.Trips[ride.Trip];
            var path = new RidePath(trip.ShapeId, run.Pattern, ride.BoardPosition, ride.AlightPosition);
            builder.AddRide(trip, path, timing, boardStop, boardAt, stop, times.Arrival(stopTime + ride.AlightPosition, run.Day));

            // Back to the round that set the ready time: later ones copied it
            round--;
            while (round > 0 && workspace.ReadyTimes(round - 1)[boardStop] == workspace.ReadyTimes(round)[boardStop])
            {
                round--;
            }

            var ready = workspace.ReadyTimes(round)[boardStop];
            if (round == 0)
            {
                return builder.Finish(boardStop, ready, boardAt);
            }

            stop = workspace.ReadyFrom(round, boardStop);
            if (stop != boardStop)
            {
                builder.AddTransferWalk(stop, workspace.RideTimes(round)[stop], boardStop, ready);
            }
        }
    }

    private IEnumerable<(int Stop, int Seconds)> StopsNear(GeoPoint point)
    {
        // Comparing degrees first rules out nearly every stop without any trigonometry
        var latitudes = _options.MaxAccessMeters / 111_000;
        var longitudes = latitudes / Math.Cos(double.DegreesToRadians(point.Lat));
        for (var stop = 0; stop < timetable.Stops.Length; stop++)
        {
            var (lat, lon) = (timetable.Stops[stop].Lat, timetable.Stops[stop].Lon);
            if (Math.Abs(lat - point.Lat) <= latitudes && Math.Abs(lon - point.Lon) <= longitudes)
            {
                var meters = Walking.DistanceMeters(point.Lat, point.Lon, lat, lon);
                if (meters <= _options.MaxAccessMeters)
                {
                    yield return (stop, Walking.EstimateSeconds(meters));
                }
            }
        }
    }
}
