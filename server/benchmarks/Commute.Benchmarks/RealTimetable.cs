using Commute.Core.Planning;
using Commute.Core.Transit;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Commute.Benchmarks;

/// <summary>The imported TTC feed, and the trips every measurement uses.</summary>
internal static class RealTimetable
{
    private const string LocalDatabase = "Host=localhost;Port=5432;Database=commutedb;Username=postgres;Password=postgres";

    /// <summary>A Wednesday without holidays: in the rush hour, and when the next day's trips come into play.</summary>
    public static readonly DateTime[] Departures = [new(2026, 12, 9, 8, 0, 0), new(2026, 12, 9, 22, 30, 0)];

    public static async Task<RaptorRouter> LoadAsync()
    {
        await using var dataSource = OpenDatabase();
        var loaded = await LoadAsync(dataSource);

        foreach (var departure in Departures)
        {
            if (!loaded.Router.Timetable.Covers(departure))
            {
                throw new InvalidOperationException($"The imported feed does not cover {departure:yyyy-MM-dd}. Change {nameof(Departures)}.");
            }
        }

        return loaded.Router;
    }

    public static NpgsqlDataSource OpenDatabase() =>
        NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("ConnectionStrings__commutedb") ?? LocalDatabase);

    public static async Task<LoadedTimetable> LoadAsync(NpgsqlDataSource dataSource) =>
        await new TimetableLoader(dataSource, NullLogger<TimetableLoader>.Instance).LoadAsync(CancellationToken.None)
        ?? throw new InvalidOperationException("No feed has been imported. Run import-gtfs first.");

    public static DateTimeOffset ToTime(RaptorRouter router, DateTime local) =>
        router.Timetable.TryFromLocal(local, out var time) ? time : throw new ArgumentException("No such local time.", nameof(local));

    /// <summary>
    /// The same 1,000 trips every time. Each end is a random point within about 400 m of a random stop, so there are
    /// more of them where there is more service.
    /// </summary>
    public static (GeoPoint From, GeoPoint To)[] CreatePairs(RaptorRouter router)
    {
        var random = new Random(20261209);
        return [.. Enumerable.Range(0, 1000).Select(_ => (RandomPoint(), RandomPoint()))];

        GeoPoint RandomPoint()
        {
            var stop = router.Timetable.Stops[random.Next(router.Timetable.Stops.Length)];
            return new GeoPoint(stop.Lat + ((random.NextDouble() - 0.5) * 0.005), stop.Lon + ((random.NextDouble() - 0.5) * 0.007));
        }
    }
}
