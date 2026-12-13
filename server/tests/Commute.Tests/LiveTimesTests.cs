using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Commute.Api.Endpoints;
using Commute.Core.Contracts;
using Commute.Core.Transit.Live;
using Commute.Infrastructure;
using Commute.Infrastructure.Realtime;
using Commute.Infrastructure.Transit;
using Google.Protobuf;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TransitRealtime;

namespace Commute.Tests;

/// <summary>From a made-up live feed through the worker and the database to a plan, with the feed in Fixtures/tiny-gtfs.</summary>
[Trait("Category", "Integration")]
public sealed class LiveTimesTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    private const string SurfaceOnly = "Live data for buses and streetcars isn't available right now, so this plan uses scheduled times for them";

    // T2 leaves 10 minutes after T1 and arrives 5 minutes after it
    private static readonly (string, string?) CloseTrips = ("stop_times.txt", TinyFeed.Read("stop_times.txt")
        .Replace("09:00:00", "08:10:00", StringComparison.Ordinal).Replace("09:20:00", "08:25:00", StringComparison.Ordinal));

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_delay_changes_the_plan_until_the_feed_goes_down()
    {
        var clock = new Clock("07:50");
        var database = await postgis.CreateDatabaseAsync();
        await using var factory = new CommuteApiFactory(database, clock: clock);
        using var client = factory.CreateClient();
        await factory.ImportAndWaitAsync(CancellationToken, CloseTrips);

        Assert.Equal(("08:00", "Scheduled times, not live", StepTiming.Scheduled, null, SurfaceOnly), await PlanAsync(client));

        // The subway answers with a web page, which must not get in the way of the buses
        byte[]? surface = Feed(clock, ("T1", 15), ("T2", 1));
        var results = new ConcurrentDictionary<string, bool>();
        using var listener = CountPolls(results);
        using var worker = StartWorker(database, clock, new FakeInternet(request => request.RequestUri!.Host == "subway.test"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>Maintenance</html>") }
            : surface is { } bytes
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        await WaitForAsync(client, status => status is [{ Feed: "surface", InUse: true }]);

        // T1 now leaves at 08:15:30, after T2
        Assert.Equal(("08:11", "Live times", StepTiming.Live, 1, null), await PlanAsync(client));
        var journey = Assert.Single((await client.GetFromJsonAsync<JourneyResponse[]>(
            "/api/transit/route?fromLat=43.65&fromLon=-79.38&toLat=43.7&toLon=-79.38&departAt=2026-12-09T07:50", CancellationToken))!);
        Assert.Equal(("T2", "live", 1.0), journey.Legs.OfType<TransitLegResponse>().Select(leg => (leg.TripId, leg.Timing, leg.DelayMinutes)).Single());
        var status = Assert.Single(await GetStatusAsync(client));
        Assert.Equal((2, 1), (status.Trips["live"], status.Trips["added"]));

        // The same answer again isn't stored again, and then there is none
        await WaitUntilAsync(() => Task.FromResult(results.ContainsKey("Surface Unchanged") && results.ContainsKey("Subway Undecodable")));
        surface = null;
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("08:11", (await PlanAsync(client)).DepartTime);
        clock.Advance(TimeSpan.FromMinutes(2));
        await WaitForAsync(client, status => status is [{ InUse: false }]);

        Assert.Equal(("08:00", "Scheduled times, not live", StepTiming.Scheduled, null, SurfaceOnly), await PlanAsync(client));
        await WaitUntilAsync(() => Task.FromResult(results.ContainsKey("Surface Failed")));

        // And back again
        surface = Feed(clock, ("T1", 2));
        await WaitForAsync(client, status => status is [{ InUse: true }]);
        Assert.Equal(("08:02", "Live times", StepTiming.Live, 2, null), await PlanAsync(client));
        await worker.StopAsync(CancellationToken);
    }

    [Fact]
    public async Task A_cancelled_trip_is_not_in_the_plan()
    {
        var clock = new Clock("07:50");
        await using var factory = new CommuteApiFactory(await postgis.CreateDatabaseAsync(), clock: clock);
        using var client = factory.CreateClient();
        await factory.ImportAndWaitAsync(CancellationToken, CloseTrips);

        await SaveAsync(factory, clock, TripDelay.Cancelled("T1", new DateOnly(2026, 12, 9)));
        await WaitForAsync(client, status => status is [{ InUse: true }]);

        Assert.Equal(("08:10", "Scheduled times, not live", StepTiming.Scheduled, null, null), await PlanAsync(client));
    }

    [Fact]
    public async Task Old_data_is_dropped_while_the_database_is_down()
    {
        var clock = new Clock("07:50");
        var database = await postgis.CreateDatabaseAsync();
        await using var factory = new CommuteApiFactory(database, clock: clock);
        using var client = factory.CreateClient();
        await factory.ImportAndWaitAsync(CancellationToken, CloseTrips);
        await SaveAsync(factory, clock, new TripDelay("T1", new DateOnly(2026, 12, 9), [900, 900, 900], [true, false, false]));
        await WaitForAsync(client, status => status is [{ InUse: true }]);

        await using var dataSource = NpgsqlDataSource.Create(database);
        await using (var command = dataSource.CreateCommand("ALTER TABLE realtime.snapshots RENAME TO gone"))
        {
            await command.ExecuteNonQueryAsync(CancellationToken);
        }

        clock.Advance(TimeSpan.FromMinutes(4));

        await WaitForAsync(client, status => status is [{ InUse: false }]);
        Assert.Equal("08:00", (await PlanAsync(client)).DepartTime);
    }

    [Fact]
    public async Task Delays_for_another_timetable_are_ignored()
    {
        var clock = new Clock("07:50");
        await using var factory = new CommuteApiFactory(await postgis.CreateDatabaseAsync(), clock: clock);
        using var client = factory.CreateClient();
        await factory.ImportAndWaitAsync(CancellationToken, CloseTrips);
        await SaveAsync(factory, clock, TripDelay.Cancelled("T1", new DateOnly(2026, 12, 9)));
        await WaitForAsync(client, status => status is [{ InUse: true }]);

        // As if the worker hasn't noticed the import yet
        await factory.ImportAndWaitAsync(CancellationToken);

        await WaitForAsync(client, status => status is [{ InUse: false }]);
        Assert.Equal("08:00", (await PlanAsync(client)).DepartTime);
    }

    private static Task SaveAsync(CommuteApiFactory factory, Clock clock, params TripDelay[] trips)
    {
        var snapshot = new SnapshotInfo(
            LiveFeed.Surface,
            clock.GetUtcNow(),
            factory.Services.GetRequiredService<TimetableProvider>().Current!.FeedId,
            new Dictionary<TripOutcome, int>());
        return factory.Services.GetRequiredService<LiveSnapshotStore>().SaveAsync(snapshot, trips, CancellationToken);
    }

    /// <summary>Leaves for stop FAR as soon as possible.</summary>
    private static async Task<(string DepartTime, string? Timing, StepTiming? StepTiming, int? DelayMinutes, string? Note)> PlanAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/plan", new StringContent("""
            { "constraints": { "origin": { "name": "Home", "lat": 43.65, "lon": -79.38 }, "start_after": "07:50",
              "stops": [{ "name": "Far", "lat": 43.7, "lon": -79.38 }], "preferences": { "modePriority": ["transit"] } } }
            """, Encoding.UTF8, "application/json"), CancellationToken);
        var result = (await response.Content.ReadFromJsonAsync<PlanWithAlternatives>(ContractJson.Options, CancellationToken))!;
        var leg = Assert.Single(result.Plan.Legs);
        var ride = Assert.Single(leg.Steps!, step => step.Route is not null);
        return (leg.DepartTime, leg.Notes!.Split(" • ")[1], ride.Timing, ride.DelayMinutes, result.FeasibilityNotes?.Single());
    }

    /// <summary>Trips that will leave their first stop this many minutes late, and one that the timetable doesn't have.</summary>
    private static byte[] Feed(Clock clock, params (string TripId, int MinutesLate)[] trips)
    {
        var message = new FeedMessage
        {
            Header = new FeedHeader { GtfsRealtimeVersion = "2.0", Timestamp = (ulong)clock.GetUtcNow().ToUnixTimeSeconds() },
        };
        foreach (var (tripId, minutesLate) in trips)
        {
            var scheduled = Clock.At(tripId == "T1" ? "08:00:30" : "08:10:00");
            message.Entity.Add(new FeedEntity
            {
                Id = tripId,
                TripUpdate = new TripUpdate
                {
                    Trip = new TripDescriptor { TripId = tripId, RouteId = "9" },
                    StopTimeUpdate =
                    {
                        new TripUpdate.Types.StopTimeUpdate
                        {
                            StopSequence = 1,
                            StopId = "A",
                            Departure = new TripUpdate.Types.StopTimeEvent { Time = scheduled.AddMinutes(minutesLate).ToUnixTimeSeconds() },
                        },
                    },
                },
            });
        }

        message.Entity.Add(new FeedEntity
        {
            Id = "extra",
            TripUpdate = new TripUpdate
            {
                Trip = new TripDescriptor { TripId = "-1", ScheduleRelationship = TripDescriptor.Types.ScheduleRelationship.New },
            },
        });
        return message.ToByteArray();
    }

    private static IHost StartWorker(string database, Clock clock, FakeInternet internet)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{DatabaseExtensions.ConnectionName}"] = database,
            ["Transit:FeedCheckInterval"] = "00:00:00.1",
            ["Realtime:PollInterval"] = "00:00:00.1",
            ["Realtime:Feeds:Surface"] = "https://surface.test/trips",
            ["Realtime:Feeds:Subway"] = "https://subway.test/trips",
        });
        builder.AddServiceDefaults();
        builder.AddCommuteDatabase();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.AddTransitRouting();
        builder.AddLiveFeedPolling();
        builder.Services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => internet));
        var host = builder.Build();
        host.Start();
        return host;
    }

    private static MeterListener CountPolls(ConcurrentDictionary<string, bool> results)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, self) =>
            {
                if (instrument.Name == "commute.realtime.polls")
                {
                    self.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => results[$"{tags[0].Value} {tags[1].Value}"] = true);
        listener.Start();
        return listener;
    }

    private static async Task<LiveFeedResponse[]> GetStatusAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<LiveFeedResponse[]>("/api/realtime/status", CancellationToken))!;

    private static Task WaitForAsync(HttpClient client, Func<LiveFeedResponse[], bool> condition) =>
        WaitUntilAsync(async () => condition(await GetStatusAsync(client)));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (!await condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    /// <summary>Starts at a time on Wednesday 2026-12-09. Timers run at normal speed.</summary>
    private sealed class Clock(string time) : TimeProvider
    {
        private long _ticks = At(time).UtcTicks;

        public static DateTimeOffset At(string time) =>
            new(DateTime.Parse($"2026-12-09T{time}", CultureInfo.InvariantCulture), TimeSpan.FromHours(-5));

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public void Advance(TimeSpan time) => Interlocked.Add(ref _ticks, time.Ticks);
    }
}
