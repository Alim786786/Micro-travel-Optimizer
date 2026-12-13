using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commute.Api.Endpoints;
using Commute.Infrastructure.Gtfs;
using Commute.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Commute.Tests;

/// <summary>Imports the feed in Fixtures/tiny-gtfs into PostGIS and reads it back, partly through the API.</summary>
[Trait("Category", "Integration")]
public sealed class GtfsImportTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset DuringTheFeed = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private CommuteApiFactory _factory = null!;
    private HttpClient _client = null!;
    private AsyncServiceScope _scope;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private CommuteDbContext DbContext => _scope.ServiceProvider.GetRequiredService<CommuteDbContext>();

    /// <summary>Every test gets its own empty database, which the API migrates when it starts.</summary>
    public async ValueTask InitializeAsync()
    {
        _factory = new CommuteApiFactory(await postgis.CreateDatabaseAsync());
        _client = _factory.CreateClient();
        _scope = _factory.Services.CreateAsyncScope();
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Imports_every_file()
    {
        var result = await ImportAsync();

        Assert.Equal(
            new Dictionary<string, long>
            {
                ["agencies"] = 1,
                ["routes"] = 3,
                ["stops"] = 7,
                ["calendars"] = 1,
                ["calendar_dates"] = 2,
                ["shapes"] = 2,
                ["trips"] = 3,
                ["stop_times"] = 8,
                ["transfers"] = 1,
                ["footpaths"] = 4,
            },
            result.Tables.ToDictionary(table => table.Table, table => table.Rows));
        Assert.Empty(result.Warnings);

        var feed = await DbContext.Feeds.SingleAsync(CancellationToken);
        Assert.True(feed.IsActive);
        Assert.Equal("tiny-1", feed.Version);

        // A date when service is removed doesn't extend the feed, but one when it is added does
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2027, 1, 1)), (feed.StartDate, feed.EndDate));

        var stop = await DbContext.Stops.SingleAsync(s => s.StopId == "A", CancellationToken);
        Assert.Equal("First St, North Side", stop.Name);
        Assert.Equal((43.65, -79.38, 4326), (stop.Location!.Y, stop.Location.X, stop.Location.SRID));
        Assert.Null((await DbContext.Stops.SingleAsync(s => s.StopId == "NODE", CancellationToken)).Location);

        var afterMidnight = await DbContext.StopTimes.SingleAsync(s => s.TripId == "NIGHT" && s.StopSequence == 6, CancellationToken);
        Assert.Equal((25 * 3600) + 600, afterMidnight.ArrivalSeconds);
        Assert.Null((await DbContext.StopTimes.SingleAsync(s => s.TripId == "T2" && s.StopSequence == 2, CancellationToken)).ArrivalSeconds);

        // Its points are out of order in the file
        var shape = await DbContext.Shapes.SingleAsync(s => s.ShapeId == "S1-COPY", CancellationToken);
        Assert.Equal([43.65, 43.653, 43.7], shape.Path.Coordinates.Select(c => c.Y));

        var transfer = await DbContext.Transfers.SingleAsync(CancellationToken);
        Assert.Equal(("A", "B", 2, 120), (transfer.FromStopId, transfer.ToStopId, transfer.TransferType, transfer.MinTransferSeconds));
    }

    [Fact]
    public async Task Footpaths_join_boardable_stops_within_400_metres_in_both_directions()
    {
        await ImportAsync();

        var footpaths = await DbContext.Footpaths
            .OrderBy(f => f.FromStopId).ThenBy(f => f.ToStopId)
            .ToListAsync(CancellationToken);

        // A to C is 444 m. The station and its entrance are closer, but no vehicle stops there.
        Assert.Equal([("A", "B"), ("B", "A"), ("B", "C"), ("C", "B")], footpaths.Select(f => (f.FromStopId, f.ToStopId)));
        Assert.Equal(333.3, footpaths[0].DistanceMeters, tolerance: 1);
        Assert.All(footpaths, f => Assert.Equal(Core.Walking.EstimateSeconds(f.DistanceMeters), f.WalkSeconds));
    }

    [Fact]
    public async Task Importing_the_same_file_again_changes_nothing_unless_forced()
    {
        using var feed = TinyFeed.Create();

        var first = await ImportAsync(feed);
        var second = await ImportAsync(feed);
        var forced = await ImportAsync(feed, force: true);

        Assert.True(second.AlreadyActive);
        Assert.Equal(first.FeedId, second.FeedId);
        Assert.False(forced.AlreadyActive);
        Assert.Equal(3, await DbContext.Trips.CountAsync(CancellationToken));
        Assert.Equal(forced.FeedId, (await DbContext.Feeds.SingleAsync(f => f.IsActive, CancellationToken)).Id);
    }

    [Fact]
    public async Task A_new_version_replaces_the_old_one()
    {
        var old = await ImportAsync();
        using var newFeed = TinyFeed.Create(("stops.txt", TinyFeed.Read("stops.txt").Replace("Second St", "Renamed St", StringComparison.Ordinal)));

        var result = await ImportAsync(newFeed);

        Assert.NotEqual(old.FeedId, result.FeedId);
        Assert.All(await DbContext.Stops.ToListAsync(CancellationToken), stop => Assert.Equal(result.FeedId, stop.FeedId));
        Assert.Equal(8, await DbContext.StopTimes.CountAsync(CancellationToken));
        Assert.Equal("Renamed St", (await DbContext.Stops.SingleAsync(s => s.StopId == "B", CancellationToken)).Name);

        // The old import stays in the history
        Assert.Equal(2, await DbContext.Feeds.CountAsync(CancellationToken));
        Assert.Equal(1, await DbContext.Feeds.CountAsync(f => f.IsActive, CancellationToken));
    }

    public static TheoryData<string, string?, string> BrokenFeeds => new()
    {
        { "stops.txt", null, "The zip is missing stops.txt." },
        { "stop_times.txt", "trip_id,arrival_time,departure_time,stop_id,stop_sequence\n", "stop_times.txt has no rows." },
        { "stop_times.txt", "trip_id,arrival_time,departure_time,stop_id,stop_sequence\nT1,8:00,8:00,A,1\n", "stop_times.txt line 2: arrival_time is not an HH:MM:SS time: '8:00'." },
        { "stop_times.txt", "trip_id,arrival_time,departure_time,stop_id,stop_sequence\nT1,08:00:00,08:00:00,GONE,1\n", "stop_times.txt refers to unknown stop 'GONE'." },
        { "stop_times.txt", "trip_id,arrival_time,departure_time,stop_id,stop_sequence\nGONE,08:00:00,08:00:00,A,1\n", "stop_times.txt refers to unknown trip 'GONE'." },
        { "trips.txt", "route_id,service_id,trip_id\nGONE,WEEKDAY,T1\n", "trips.txt refers to unknown route 'GONE'." },
    };

    [Theory]
    [MemberData(nameof(BrokenFeeds))]
    public async Task A_broken_feed_leaves_the_old_one_active(string fileName, string? content, string message)
    {
        var good = await ImportAsync();
        using var broken = TinyFeed.Create((fileName, content));

        var exception = await Assert.ThrowsAsync<GtfsImportException>(() => ImportAsync(broken));

        Assert.Equal(message, exception.Message);
        Assert.Equal(good.FeedId, (await DbContext.Feeds.SingleAsync(CancellationToken)).Id);
        Assert.Equal(8, await DbContext.StopTimes.CountAsync(CancellationToken));
        Assert.Equal(4, await DbContext.Footpaths.CountAsync(CancellationToken));
    }

    [Fact]
    public async Task Warns_when_the_feed_has_no_service_today()
    {
        // 23:00 on 1 January in Toronto is still inside the feed, although it is already 2 January in UTC
        var lastEvening = await ImportAsync(now: new DateTimeOffset(2027, 1, 2, 4, 0, 0, TimeSpan.Zero), force: true);
        var dayAfter = await ImportAsync(now: new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero), force: true);

        Assert.Empty(lastEvening.Warnings);
        Assert.Equal(["The feed has no service today: it covers 2026-11-01 to 2027-01-01."], dayAfter.Warnings);
    }

    [Fact]
    public async Task Stops_near_returns_boardable_stops_nearest_first()
    {
        await ImportAsync();

        var stops = await _client.GetFromJsonAsync<List<NearbyStop>>("/api/stops/near?lat=43.6531&lon=-79.38&radius=400", CancellationToken);
        var byDefault = await _client.GetFromJsonAsync<List<NearbyStop>>("/api/stops/near?lat=43.6531&lon=-79.38", CancellationToken);
        var nowhere = await _client.GetFromJsonAsync<List<NearbyStop>>("/api/stops/near?lat=0&lon=0", CancellationToken);

        Assert.Equal(["B", "C", "A"], stops!.Select(stop => stop.Id));
        Assert.Equal(11.1, stops![0].DistanceMeters, tolerance: 0.1);
        Assert.Equal(("102", "Second St", 43.653, -79.38), (stops[0].Code, stops[0].Name, stops[0].Lat, stops[0].Lon));
        Assert.Equal(3, byDefault!.Count);
        Assert.Empty(nowhere!);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?lat=43.65")]
    [InlineData("?lat=abc&lon=-79.38")]
    [InlineData("?lat=91&lon=-79.38")]
    [InlineData("?lat=NaN&lon=-79.38")]
    [InlineData("?lat=43.65&lon=181")]
    [InlineData("?lat=43.65&lon=-79.38&radius=0")]
    [InlineData("?lat=43.65&lon=-79.38&radius=2001")]
    public async Task Stops_near_rejects_bad_input(string query)
    {
        var response = await _client.GetAsync("/api/stops/near" + query, CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEmpty((await response.Content.ReadFromJsonAsync<ErrorResponse>(CancellationToken))!.Error);
    }

    [Fact]
    public async Task Routes_are_in_numeric_order()
    {
        await ImportAsync();

        var routes = await _client.GetFromJsonAsync<List<RouteSummary>>("/api/routes", CancellationToken);

        Assert.Equal(["9", "10", "99"], routes!.Select(route => route.ShortName));
        Assert.Equal(new RouteSummary("9", "9", "Line \"Nine\", Downtown", 1, "#D5C82B", "#000000"), routes![0]);
        Assert.Null(routes[1].Color);
    }

    [Fact]
    public async Task Route_shape_is_geojson_with_one_line_per_distinct_path()
    {
        await ImportAsync();

        var response = await _client.GetAsync("/api/routes/9/shape", CancellationToken);
        var geoJson = await response.Content.ReadFromJsonAsync<JsonElement>(CancellationToken);

        Assert.Equal("application/geo+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(
            """
            {"features":[{"geometry":{"coordinates":[[-79.38,43.65],[-79.38,43.653],[-79.38,43.7]],"type":"LineString"},"properties":{"routeId":"9","shapeId":"S1","directionId":0,"headsign":"Downtown","tripCount":2},"type":"Feature"}],"type":"FeatureCollection"}
            """,
            geoJson.GetRawText());
    }

    [Fact]
    public async Task Route_shape_tells_an_unknown_route_from_one_without_a_path()
    {
        await ImportAsync();

        var unknown = await _client.GetAsync("/api/routes/nope/shape", CancellationToken);
        var withoutPath = await _client.GetFromJsonAsync<JsonElement>("/api/routes/99/shape", CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("There is no route 'nope'.", (await unknown.Content.ReadFromJsonAsync<ErrorResponse>(CancellationToken))!.Error);
        Assert.Equal(0, withoutPath.GetProperty("features").GetArrayLength());
    }

    [Theory]
    [InlineData("/api/stops/near?lat=43.65&lon=-79.38")]
    [InlineData("/api/routes")]
    [InlineData("/api/routes/9/shape")]
    public async Task Endpoints_say_so_when_nothing_has_been_imported(string path)
    {
        var response = await _client.GetAsync(path, CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("import-gtfs", (await response.Content.ReadFromJsonAsync<ErrorResponse>(CancellationToken))!.Error, StringComparison.Ordinal);
    }

    private async Task<GtfsImportResult> ImportAsync(TinyFeed? feed = null, bool force = false, DateTimeOffset? now = null)
    {
        using var ownFeed = feed is null ? TinyFeed.Create() : null;
        using var file = await (feed ?? ownFeed!).OpenAsync(CancellationToken);
        var importer = new GtfsImporter(
            _factory.Services.GetRequiredService<NpgsqlDataSource>(),
            new FixedTimeProvider(now ?? DuringTheFeed),
            NullLogger<GtfsImporter>.Instance);

        return await importer.ImportAsync(file, force, CancellationToken);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
