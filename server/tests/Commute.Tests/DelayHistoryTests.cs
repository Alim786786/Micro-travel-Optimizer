using Commute.Core.Transit.Live;
using Commute.Infrastructure.Persistence;
using Commute.Infrastructure.Realtime;
using Commute.Infrastructure.Transit;
using Commute.Tests.Transit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Commute.Tests;

public sealed class DelayHistoryTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    private static readonly DateOnly Wednesday = new(2026, 12, 9);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Summarizes_the_trips_on_the_road()
    {
        var timetable = new TestNetwork().FarApart("A", "B", "C").AddTrip("T", "A 08:00, B 08:10, C 08:20").Build();
        TripDelay At(string trip, int delay, int nextStop) => new(
            trip, Wednesday, [.. Enumerable.Range(0, 3).Select(stop => stop == nextStop ? delay : 9999)], [.. Enumerable.Range(0, 3).Select(stop => stop >= nextStop)]);

        var routes = RouteDelay.Summarize(timetable,
        [
            At("T", -61, 1), At("T", -60, 2), At("T", 300, 1), At("T", 301, 2),
            At("T", 0, 0), // Still at its first stop
            At("T", 0, 3), // Nothing is predicted
            At("unknown", 0, 1), TripDelay.Cancelled("T", Wednesday),
        ]);

        Assert.Equal([new RouteDelay("route-T", 4, TimeSpan.FromSeconds(120), 2)], routes);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Adds_to_the_history_every_5_minutes_for_a_week()
    {
        var clock = new TestClock("08:03");
        var database = await postgis.CreateDatabaseAsync();
        await using var api = new CommuteApiFactory(database, clock: clock);
        using var client = api.CreateClient();
        await api.ImportAndWaitAsync(CancellationToken);
        var history = new DelayHistoryStore(api.Services.GetRequiredService<NpgsqlDataSource>());
        await history.SaveAsync(clock.GetUtcNow().AddDays(-7).AddMinutes(-1), [new RouteDelay("old", 1, TimeSpan.Zero, 1)], CancellationToken);
        await history.SaveAsync(clock.GetUtcNow().AddDays(-7).AddHours(1), [new RouteDelay("kept", 1, TimeSpan.Zero, 1)], CancellationToken);
        await SaveSnapshotAsync(delay: 60);

        using var worker = LiveWorker.Start(database, clock, new FakeInternet(_ => throw new HttpRequestException("Down")));
        await WaitForAsync("kept 1 0 1", "08:00 9 1 60 1");

        // Later in the same period nothing is added, and neither is an old snapshot in the next one
        await SaveSnapshotAsync(delay: 120);
        clock.Advance(TimeSpan.FromMinutes(1.5));
        await Task.Delay(500, CancellationToken);
        clock.Advance(TimeSpan.FromMinutes(5));
        await Task.Delay(500, CancellationToken);
        Assert.Equal(["kept 1 0 1", "08:00 9 1 60 1"], await ReadAsync());

        await SaveSnapshotAsync(delay: 600);
        await WaitForAsync("kept 1 0 1", "08:00 9 1 60 1", "08:05 9 1 600 0");
        await worker.StopAsync(CancellationToken);

        Task SaveSnapshotAsync(int delay) => api.Services.GetRequiredService<LiveSnapshotStore>().SaveAsync(
            new SnapshotInfo(
                LiveFeed.Surface, clock.GetUtcNow(), api.Services.GetRequiredService<TimetableProvider>().Current!.FeedId, new Dictionary<TripOutcome, int>()),
            [new TripDelay("T1", Wednesday, [0, delay, delay], [false, true, true])],
            CancellationToken);

        Task WaitForAsync(params string[] rows) => LiveWorker.WaitUntilAsync(async () => rows.SequenceEqual(await ReadAsync()));

        async Task<List<string>> ReadAsync()
        {
            using var scope = api.Services.CreateScope();
            var rows = await scope.ServiceProvider.GetRequiredService<CommuteDbContext>().DelayHistory.AsNoTracking()
                .OrderBy(row => row.PeriodStart).ToListAsync(CancellationToken);
            return rows.ConvertAll(row =>
                $"{(row.RouteId == "kept" ? "" : $"{row.PeriodStart.ToOffset(TimeSpan.FromHours(-5)):HH:mm} ")}{row.RouteId} {row.Trips} {row.AverageDelaySeconds} {row.OnTime}");
        }
    }
}
