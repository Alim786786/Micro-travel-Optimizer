using System.Diagnostics;
using Commute.Core.Planning;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Realtime;

namespace Commute.Benchmarks;

/// <summary>
/// Measures what live delays cost, and checks the router's answers with them. It uses the last snapshots that the worker
/// stored, at the time they were made, however long ago that is.
/// </summary>
internal static class LiveRun
{
    public static async Task<bool> RunAsync()
    {
        await using var dataSource = RealTimetable.OpenDatabase();
        var loaded = await RealTimetable.LoadAsync(dataSource);
        var snapshots = (await new LiveSnapshotStore(dataSource).ReadAsync(_ => false, CancellationToken.None))
            .FindAll(snapshot => snapshot.Info.GtfsFeedId == loaded.FeedId);
        if (snapshots.Count == 0)
        {
            Console.WriteLine("There are no live snapshots for this timetable. Start the worker first.");
            return false;
        }

        var router = loaded.Router;
        var trips = snapshots.SelectMany(snapshot => snapshot.Trips!).ToList();
        var feeds = snapshots.Select(snapshot => snapshot.Info.Feed).ToHashSet();
        var now = TimeZoneInfo.ConvertTime(snapshots.Max(snapshot => snapshot.Info.Timestamp), router.Timetable.TimeZone).DateTime;
        now = now.AddSeconds(-now.Second).AddMinutes(1);
        var today = DateOnly.FromDateTime(now);
        Console.WriteLine($"{trips.Count:N0} trips with delays from {string.Join(" and ", feeds)}, for {now:yyyy-MM-dd HH:mm}");

        var live = MeasureCreation(router, trips, feeds, today);

        var pairs = RealTimetable.CreatePairs(router);
        var time = RealTimetable.ToTime(router, now);
        foreach (var round in new[] { "warm-up", "measured" })
        {
            foreach (var delays in new[] { null, live })
            {
                var milliseconds = pairs.Select(pair =>
                {
                    var start = Stopwatch.GetTimestamp();
                    router.FindJourneys(pair.From, pair.To, time, delays);
                    return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }).Order().ToArray();
                Console.WriteLine($"{round}, {(delays is null ? "scheduled" : "live"),-9}: {milliseconds.Length} queries, p50 {milliseconds[milliseconds.Length / 2]:F2} ms, "
                    + $"p95 {milliseconds[(int)(milliseconds.Length * 0.95)]:F2} ms, mean {milliseconds.Average():F2} ms");
            }
        }

        foreach (var delays in new[] { null, live, null, live })
        {
            Console.WriteLine(delays is null ? "Plans, scheduled:" : "Plans, live:");
            await PlanRun.RunAsync(loaded with { Live = delays }, now, [3, 5, 10]);
        }

        // Some of the trips are nearly over by now, and at night the next service day matters
        return VerifyRun.Compare(router, pairs, now, live) & VerifyRun.Compare(router, pairs, now.AddMinutes(15), live);
    }

    /// <summary>What the API does for every new snapshot.</summary>
    private static LiveTimetable MeasureCreation(RaptorRouter router, List<TripDelay> trips, HashSet<LiveFeed> feeds, DateOnly today)
    {
        // Kept by the router from the first use on, so not part of the cost of a snapshot
        router.GetWindow(today);
        router.GetWindow(today.AddDays(1));

        var milliseconds = new List<double>();
        for (var i = 0; i < 30; i++)
        {
            var start = Stopwatch.GetTimestamp();
            LiveTimetable.Create(router, trips, feeds, today);
            milliseconds.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        var before = GC.GetTotalMemory(forceFullCollection: true);
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var live = LiveTimetable.Create(router, trips, feeds, today);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        var kept = GC.GetTotalMemory(forceFullCollection: true) - before;

        var measured = milliseconds.Skip(10).Order().ToArray();
        Console.WriteLine($"Applying a snapshot: first {milliseconds[0]:F0} ms, then median {measured[measured.Length / 2]:F0} ms, max {measured[^1]:F0} ms; "
            + $"{allocated / 1048576.0:F1} MB allocated, {kept / 1048576.0:F1} MB kept");
        var day = live.GetDay(today)!.Value;
        Console.WriteLine($"Runs today: {router.GetWindow(today).Runs.Length:N0} scheduled, {day.Window.Runs.Length:N0} with delays");
        return live;
    }
}
