namespace Commute.Core.Transit;

/// <summary>A pattern's trips on one service day.</summary>
/// <param name="Day">Index into <see cref="ServiceWindow.DayOffsets"/>.</param>
/// <param name="FirstTrip">Where its trips start in <see cref="ServiceWindow.RunTrips"/>.</param>
/// <param name="FirstDeparture">When its first trip starts, in seconds from the start of the query's date.</param>
/// <param name="LastArrival">When its last trip ends, likewise.</param>
internal readonly record struct Run(int Pattern, int Day, int FirstTrip, int TripCount, int FirstDeparture, int LastArrival);

/// <summary>
/// Everything that runs around one date: that service day, the trips of earlier ones that go on past midnight, and
/// the next one, for journeys that start late in the evening.
/// </summary>
internal sealed class ServiceWindow
{
    /// <summary>
    /// Trips that end this long before the date starts are still included, because a delay could move them into it,
    /// and the date itself can start an hour early when the clocks change.
    /// </summary>
    private const int MarginSeconds = 3 * 3600;

    private const int SecondsPerDay = 86_400;

    private readonly Timetable _timetable;

    private ServiceWindow(Timetable timetable, int[] dayDeltas, int[] dayOffsets, Run[] runs, int[] runTrips)
    {
        _timetable = timetable;
        DayDeltas = dayDeltas;
        DayOffsets = dayOffsets;
        Runs = runs;
        RunTrips = runTrips;
        (FirstBoarding, BoardingRuns, BoardingPositions) = IndexBoardings(timetable, runs);
    }

    /// <summary>Per service day, how many days it is after the query's date.</summary>
    public int[] DayDeltas { get; }

    /// <summary>Per service day, when it starts in seconds from the start of the query's date.</summary>
    public int[] DayOffsets { get; }

    public Run[] Runs { get; }

    /// <summary>Trip indexes. Within a run no trip overtakes an earlier one.</summary>
    public int[] RunTrips { get; }

    /// <summary>The places to board at stop s are at FirstBoarding[s] up to, not including, FirstBoarding[s + 1].</summary>
    public int[] FirstBoarding { get; }
    public int[] BoardingRuns { get; }

    /// <summary>The position of the stop within the run's pattern.</summary>
    public int[] BoardingPositions { get; }

    public static ServiceWindow Create(Timetable timetable, DateOnly date)
    {
        var dayDeltas = GetDayDeltas(timetable);
        var dayOffsets = GetDayOffsets(timetable, date, dayDeltas);
        var times = new ScheduledTimes(timetable.Arrivals, timetable.Departures, dayOffsets);

        var runs = new List<Run>();
        for (var day = 0; day < dayDeltas.Length; day++)
        {
            var serviceDate = date.AddDays(dayDeltas[day]);
            for (var index = 0; index < timetable.Patterns.Length; index++)
            {
                var pattern = timetable.Patterns[index];
                if (!timetable.ServiceDates[pattern.Service].Contains(serviceDate))
                {
                    continue;
                }

                var run = CreateRun(timetable, index, day, timetable.PatternTrips, pattern.FirstTrip, pattern.TripCount, times);
                if (run.LastArrival >= -MarginSeconds)
                {
                    runs.Add(run);
                }
            }
        }

        return new ServiceWindow(timetable, dayDeltas, dayOffsets, [.. runs], timetable.PatternTrips);
    }

    /// <summary>
    /// The same window for other times, such as live delays. Trips that now overtake each other are put in separate
    /// runs, and cancelled ones are left out. That makes it too slow to do for each query: do it once each time the delays change.
    /// </summary>
    public ServiceWindow WithTimes<TTimes>(TTimes times) where TTimes : struct, ITripTimes
    {
        var runs = new List<Run>(Runs.Length);
        var runTrips = new List<int>(RunTrips.Length);
        foreach (var run in Runs)
        {
            var stopCount = _timetable.Patterns[run.Pattern].StopCount;
            var trips = RunTrips.AsSpan(run.FirstTrip, run.TripCount).ToArray();
            if (Array.Exists(trips, trip => times.IsCancelled(trip, run.Day)))
            {
                trips = Array.FindAll(trips, trip => !times.IsCancelled(trip, run.Day));
                if (trips.Length == 0)
                {
                    continue;
                }
            }

            var groups = TripOrder.IsFifo(trips, _timetable.TripFirstStopTime, stopCount, times, run.Day)
                ? [trips]
                : TripOrder.Split(trips, _timetable.TripFirstStopTime, stopCount, times, run.Day);

            foreach (var group in groups)
            {
                var firstTrip = runTrips.Count;
                runTrips.AddRange(group);
                runs.Add(CreateRun(_timetable, run.Pattern, run.Day, group, 0, group.Length, times) with { FirstTrip = firstTrip });
            }
        }

        return new ServiceWindow(_timetable, DayDeltas, DayOffsets, [.. runs], [.. runTrips]);
    }

    /// <summary>Equal for dates that have the same window, which is most dates: every ordinary Wednesday, for example.</summary>
    public static string GetKey(Timetable timetable, DateOnly date)
    {
        var dayDeltas = GetDayDeltas(timetable);
        var services = dayDeltas.Select(delta => string.Join(
            ',', Enumerable.Range(0, timetable.ServiceDates.Length)
                .Where(service => timetable.ServiceDates[service].Contains(date.AddDays(delta)))));

        return string.Join('|', services.Concat([string.Join(',', GetDayOffsets(timetable, date, dayDeltas))]));
    }

    private static int[] GetDayDeltas(Timetable timetable)
    {
        var daysBack = (timetable.LastArrival + MarginSeconds) / SecondsPerDay;
        return [0, .. Enumerable.Range(1, daysBack).Select(days => -days), 1];
    }

    private static int[] GetDayOffsets(Timetable timetable, DateOnly date, int[] dayDeltas)
    {
        var start = timetable.DayStart(date);
        return [.. dayDeltas.Select(delta => (int)(timetable.DayStart(date.AddDays(delta)) - start).TotalSeconds)];
    }

    private static Run CreateRun<TTimes>(
        Timetable timetable, int pattern, int day, int[] trips, int firstTrip, int tripCount, TTimes times)
        where TTimes : struct, ITripTimes
    {
        var start = timetable.TripFirstStopTime[trips[firstTrip]];
        var end = timetable.TripFirstStopTime[trips[firstTrip + tripCount - 1]] + timetable.Patterns[pattern].StopCount - 1;
        return new Run(pattern, day, firstTrip, tripCount, times.Departure(start, day), times.Arrival(end, day));
    }

    private static (int[] First, int[] Runs, int[] Positions) IndexBoardings(Timetable timetable, Run[] runs)
    {
        var first = new int[timetable.Stops.Length + 1];
        foreach (var (stop, _, _) in Boardings(timetable, runs))
        {
            first[stop + 1]++;
        }

        for (var stop = 0; stop < timetable.Stops.Length; stop++)
        {
            first[stop + 1] += first[stop];
        }

        var next = first.AsSpan(0, timetable.Stops.Length).ToArray();
        var boardingRuns = new int[first[^1]];
        var positions = new int[first[^1]];
        foreach (var (stop, run, position) in Boardings(timetable, runs))
        {
            boardingRuns[next[stop]] = run;
            positions[next[stop]++] = position;
        }

        return (first, boardingRuns, positions);
    }

    private static IEnumerable<(int Stop, int Run, int Position)> Boardings(Timetable timetable, Run[] runs)
    {
        for (var run = 0; run < runs.Length; run++)
        {
            var pattern = timetable.Patterns[runs[run].Pattern];
            for (var position = 0; position < pattern.StopCount; position++)
            {
                if (timetable.PatternStopUses[pattern.FirstStop + position].HasFlag(StopUse.Board))
                {
                    yield return (timetable.PatternStops[pattern.FirstStop + position], run, position);
                }
            }
        }
    }
}
