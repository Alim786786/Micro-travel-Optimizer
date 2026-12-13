using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using Commute.Core.Transit;

namespace Commute.Benchmarks;

/// <summary>Times one query after another, on one thread, for many different trips.</summary>
internal static class LatencyRun
{
    public static async Task RunAsync()
    {
        Console.WriteLine($"{RuntimeInformation.OSDescription}, {RuntimeInformation.FrameworkDescription}, "
            + $"{Environment.ProcessorCount} logical processors, {(GCSettings.IsServerGC ? "server" : "workstation")} GC");

        var memoryBefore = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();
        var router = await RealTimetable.LoadAsync();
        var loadTime = stopwatch.Elapsed;
        var timetable = router.Timetable;
        Console.WriteLine($"Timetable: {timetable.StopCount:N0} stops, {timetable.TripCount:N0} trips, {timetable.PatternCount:N0} patterns, "
            + $"{timetable.StopTimeCount:N0} stop times, {timetable.FootpathCount:N0} footpaths");
        Console.WriteLine($"Loaded in {loadTime.TotalSeconds:F1} s; {ToMegabytes(GC.GetTotalMemory(forceFullCollection: true) - memoryBefore):F0} MB in memory, "
            + $"peak working set {ToMegabytes(Process.GetCurrentProcess().PeakWorkingSet64):F0} MB");

        var pairs = RealTimetable.CreatePairs(router);
        foreach (var departure in RealTimetable.Departures)
        {
            var time = RealTimetable.ToTime(router, departure);
            stopwatch.Restart();
            router.FindJourneys(pairs[0].From, pairs[0].To, time);
            var firstQuery = stopwatch.Elapsed;

            // The first pass lets the JIT finish optimizing; the second is the measurement
            Measure(router, pairs, time);
            var results = Measure(router, pairs, time);

            var sorted = results.Select(result => result.Elapsed.TotalMilliseconds).Order().ToArray();
            Console.WriteLine($"{departure:yyyy-MM-dd HH:mm}, {sorted.Length} queries: p50 {Percentile(sorted, 0.5):F2} ms, p95 {Percentile(sorted, 0.95):F2} ms, "
                + $"p99 {Percentile(sorted, 0.99):F2} ms, max {sorted[^1]:F2} ms, mean {sorted.Average():F2} ms; first query {firstQuery.TotalMilliseconds:F0} ms; "
                + $"{results.Count(result => result.Journeys == 0)} without a journey, {results.Average(result => result.Journeys):F1} journeys on average");
        }

        Console.WriteLine($"After the queries: {ToMegabytes(GC.GetTotalMemory(forceFullCollection: true) - memoryBefore):F0} MB in memory");
        GC.KeepAlive(router);
    }

    private static List<(TimeSpan Elapsed, int Journeys)> Measure(RaptorRouter router, (GeoPoint From, GeoPoint To)[] pairs, DateTimeOffset time)
    {
        var results = new List<(TimeSpan, int)>(pairs.Length);
        foreach (var (from, to) in pairs)
        {
            var start = Stopwatch.GetTimestamp();
            var journeys = router.FindJourneys(from, to, time);
            results.Add((Stopwatch.GetElapsedTime(start), journeys.Count));
        }

        return results;
    }

    /// <summary>The smallest value that at least this share of the values doesn't exceed.</summary>
    private static double Percentile(double[] sorted, double share) => sorted[(int)Math.Ceiling(share * sorted.Length) - 1];

    private static double ToMegabytes(long bytes) => bytes / 1024.0 / 1024.0;
}
