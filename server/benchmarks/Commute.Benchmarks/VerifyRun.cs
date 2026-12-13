using Commute.Core;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;

namespace Commute.Benchmarks;

/// <summary>
/// Checks the router's answers on the real timetable against a search without any of its shortcuts: in each round it
/// rides every trip of three days. Small random networks, which the unit tests use, can't show problems with real data.
/// </summary>
internal static class VerifyRun
{
    private const int Never = int.MaxValue / 2;

    public static async Task<bool> RunAsync()
    {
        var router = await RealTimetable.LoadAsync();
        var pairs = RealTimetable.CreatePairs(router);
        var isRight = true;
        foreach (var departure in RealTimetable.Departures)
        {
            isRight &= Compare(router, pairs, departure, live: null);
        }

        return isRight;
    }

    /// <param name="live">Delays to use in both searches.</param>
    public static bool Compare(RaptorRouter router, (GeoPoint From, GeoPoint To)[] pairs, DateTime departure, LiveTimetable? live)
    {
        var time = RealTimetable.ToTime(router, departure);
        var date = DateOnly.FromDateTime(departure);
        var window = router.GetWindow(date);
        var (journeyCount, liveRides, wrong) = (0, 0, 0);
        Parallel.ForEach(pairs, pair =>
        {
            var journeys = router.FindJourneys(pair.From, pair.To, time, live);
            var actual = journeys.Select(j => ((int)(j.ArriveAt - time).TotalSeconds, j.Transfers)).ToList();
            var expected = live?.GetDay(date) is { } day
                ? Search(router.Timetable, pair.From, pair.To, departure, day.Times, window.DayDeltas)
                : Search(router.Timetable, pair.From, pair.To, departure, new ScheduledTimes(router.Timetable, window), window.DayDeltas);
            Interlocked.Add(ref journeyCount, journeys.Count);
            Interlocked.Add(ref liveRides, journeys.Sum(j => j.Legs.Count(leg => leg is RideLeg { Timing.IsLive: true })));
            if (!expected.SequenceEqual(actual))
            {
                Interlocked.Increment(ref wrong);
                Console.WriteLine($"{pair} at {departure}: expected {string.Join(' ', expected)} but found {string.Join(' ', actual)}");
            }
        });

        Console.WriteLine($"{departure:yyyy-MM-dd HH:mm}: compared {journeyCount} journeys for {pairs.Length} trips, with {liveRides} live rides. "
            + (wrong == 0 ? "All the same." : $"{wrong} trips differ."));
        return wrong == 0;
    }

    /// <returns>Seconds after the departure and transfers, fastest first.</returns>
    private static List<(int Arrival, int Transfers)> Search<TTimes>(
        Timetable timetable, GeoPoint from, GeoPoint to, DateTime departure, TTimes times, int[] dayDeltas)
        where TTimes : struct, ITripTimes
    {
        var defaults = new RaptorOptions();
        var start = (int)departure.TimeOfDay.TotalSeconds;
        var best = start + (int)defaults.MaxDuration.TotalSeconds + 1;
        var result = new List<(int, int)>();

        var ready = new int[timetable.Stops.Length];
        var egress = new int[timetable.Stops.Length];
        for (var stop = 0; stop < ready.Length; stop++)
        {
            ready[stop] = WalkSeconds(from, timetable.Stops[stop], defaults.MaxAccessMeters) is { } access ? start + access : Never;
            egress[stop] = WalkSeconds(to, timetable.Stops[stop], defaults.MaxAccessMeters) ?? Never;
        }

        var walkMeters = Walking.DistanceMeters(from.Lat, from.Lon, to.Lat, to.Lon);
        if (walkMeters <= defaults.MaxWalkOnlyMeters)
        {
            best = start + Walking.EstimateSeconds(walkMeters);
            result.Add((best - start, 0));
        }

        for (var ride = 1; ride <= defaults.MaxRides; ride++)
        {
            var arrivals = new int[ready.Length];
            Array.Fill(arrivals, Never);
            for (var day = 0; day < dayDeltas.Length; day++)
            {
                RideEveryTrip(timetable, DateOnly.FromDateTime(departure).AddDays(dayDeltas[day]), day, times, ready, arrivals);
            }

            var fastest = arrivals.Zip(egress, (arrival, walk) => arrival + walk).Min();
            if (fastest < best)
            {
                best = fastest;
                result.RemoveAll(journey => journey.Item2 == ride - 1);
                result.Insert(0, (best - start, ride - 1));
            }

            for (var stop = 0; stop < arrivals.Length; stop++)
            {
                ready[stop] = Math.Min(ready[stop], arrivals[stop]);
                for (var i = timetable.FirstFootpath[stop]; i < timetable.FirstFootpath[stop + 1]; i++)
                {
                    var neighbour = timetable.FootpathStops[i];
                    ready[neighbour] = Math.Min(ready[neighbour], arrivals[stop] + timetable.FootpathSeconds[i]);
                }
            }
        }

        return result;
    }

    private static void RideEveryTrip<TTimes>(Timetable timetable, DateOnly date, int day, TTimes times, int[] ready, int[] arrivals)
        where TTimes : struct, ITripTimes
    {
        foreach (var pattern in timetable.Patterns)
        {
            if (!timetable.ServiceDates[pattern.Service].Contains(date))
            {
                continue;
            }

            for (var i = 0; i < pattern.TripCount; i++)
            {
                var trip = timetable.PatternTrips[pattern.FirstTrip + i];
                if (times.IsCancelled(trip, day))
                {
                    continue;
                }

                var stopTime = timetable.TripFirstStopTime[trip];
                var isOnBoard = false;
                for (var position = 0; position < pattern.StopCount; position++)
                {
                    var stop = timetable.PatternStops[pattern.FirstStop + position];
                    var use = timetable.PatternStopUses[pattern.FirstStop + position];
                    if (isOnBoard && use.HasFlag(StopUse.Alight))
                    {
                        arrivals[stop] = Math.Min(arrivals[stop], times.Arrival(stopTime + position, day));
                    }

                    isOnBoard |= use.HasFlag(StopUse.Board) && ready[stop] <= times.Departure(stopTime + position, day);
                }
            }
        }
    }

    private static int? WalkSeconds(GeoPoint point, TransitStop stop, double maxMeters)
    {
        var meters = Walking.DistanceMeters(point.Lat, point.Lon, stop.Lat, stop.Lon);
        return meters <= maxMeters ? Walking.EstimateSeconds(meters) : null;
    }
}
