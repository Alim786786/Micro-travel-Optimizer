using Commute.Core;
using Commute.Core.Transit;

namespace Commute.Benchmarks;

/// <summary>
/// Checks the router's answers on the real timetable against a search without any of its shortcuts: in each round it
/// rides every trip of three days. Small random networks, which the unit tests use, can't show problems with real data.
/// </summary>
internal static class VerifyRun
{
    private const int Never = int.MaxValue / 2;
    private const int SecondsPerDay = 86_400;

    public static async Task<bool> RunAsync()
    {
        var router = await RealTimetable.LoadAsync();
        var pairs = RealTimetable.CreatePairs(router);
        var wrong = 0;
        foreach (var departure in RealTimetable.Departures)
        {
            var time = RealTimetable.ToTime(router, departure);
            var journeyCount = 0;
            Parallel.ForEach(pairs, pair =>
            {
                var journeys = router.FindJourneys(pair.From, pair.To, time);
                var actual = journeys.Select(j => ((int)(j.ArriveAt - time).TotalSeconds, j.Transfers)).ToList();
                var expected = Search(router.Timetable, pair.From, pair.To, departure);
                Interlocked.Add(ref journeyCount, journeys.Count);
                if (!expected.SequenceEqual(actual))
                {
                    Interlocked.Increment(ref wrong);
                    Console.WriteLine($"{pair} at {departure}: expected {string.Join(' ', expected)} but found {string.Join(' ', actual)}");
                }
            });

            Console.WriteLine($"{departure:yyyy-MM-dd HH:mm}: compared {journeyCount} journeys for {pairs.Length} trips");
        }

        Console.WriteLine(wrong == 0 ? "All the same." : $"{wrong} trips differ.");
        return wrong == 0;
    }

    /// <returns>Seconds after the departure and transfers, fastest first.</returns>
    private static List<(int Arrival, int Transfers)> Search(Timetable timetable, GeoPoint from, GeoPoint to, DateTime departure)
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
            for (var delta = -1; delta <= 1; delta++)
            {
                RideEveryTrip(timetable, DateOnly.FromDateTime(departure).AddDays(delta), delta * SecondsPerDay, ready, arrivals);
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

    private static void RideEveryTrip(Timetable timetable, DateOnly date, int offset, int[] ready, int[] arrivals)
    {
        foreach (var pattern in timetable.Patterns)
        {
            if (!timetable.ServiceDates[pattern.Service].Contains(date))
            {
                continue;
            }

            for (var i = 0; i < pattern.TripCount; i++)
            {
                var stopTime = timetable.TripFirstStopTime[timetable.PatternTrips[pattern.FirstTrip + i]];
                var isOnBoard = false;
                for (var position = 0; position < pattern.StopCount; position++)
                {
                    var stop = timetable.PatternStops[pattern.FirstStop + position];
                    var use = timetable.PatternStopUses[pattern.FirstStop + position];
                    if (isOnBoard && use.HasFlag(StopUse.Alight))
                    {
                        arrivals[stop] = Math.Min(arrivals[stop], timetable.Arrivals[stopTime + position] + offset);
                    }

                    isOnBoard |= use.HasFlag(StopUse.Board) && ready[stop] <= timetable.Departures[stopTime + position] + offset;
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
