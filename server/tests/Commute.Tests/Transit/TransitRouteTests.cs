using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commute.Api.Endpoints;
using Commute.Core.Transit;
using Commute.Infrastructure.Gtfs;
using Commute.Infrastructure.Transit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Commute.Tests.Transit;

/// <summary>Imports the feed in Fixtures/tiny-gtfs while the API runs, and asks it for journeys.</summary>
[Trait("Category", "Integration")]
public sealed class TransitRouteTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>, IAsyncLifetime
{
    // From 111 m south of stop A to 111 m north of stop FAR
    private const string Points = "fromLat=43.649&fromLon=-79.38&toLat=43.701&toLon=-79.38";

    private CommuteApiFactory _factory = null!;
    private HttpClient _client = null!;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private TimetableProvider Timetables => _factory.Services.GetRequiredService<TimetableProvider>();

    public async ValueTask InitializeAsync()
    {
        _factory = new CommuteApiFactory(await postgis.CreateDatabaseAsync());
        _client = _factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Returns_journeys_with_their_legs()
    {
        await ImportAndWaitAsync();

        var journeys = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/transit/route?{Points}&departAt=2026-12-09T07:50", CancellationToken);

        // The walks are 111.2 m * 1.3 / 1.35 m/s = 108 s; trip T1 leaves at 08:00:30
        var expected = JsonSerializer.Deserialize<JsonElement>(
            """
            [{
              "departAt": "2026-12-09T07:58:42-05:00", "arriveAt": "2026-12-09T08:21:48-05:00", "transfers": 0,
              "legs": [
                {
                  "mode": "walk", "distanceMeters": 144.5534,
                  "from": { "stopId": null, "name": null, "lat": 43.649, "lon": -79.38 },
                  "to": { "stopId": "A", "name": "First St, North Side", "lat": 43.65, "lon": -79.38 },
                  "departAt": "2026-12-09T07:58:42-05:00", "arriveAt": "2026-12-09T08:00:30-05:00"
                },
                {
                  "mode": "transit",
                  "route": { "id": "9", "shortName": "9", "longName": "Line \"Nine\", Downtown", "type": 1, "color": "#D5C82B", "textColor": "#000000" },
                  "headsign": "Downtown", "tripId": "T1",
                  "from": { "stopId": "A", "name": "First St, North Side", "lat": 43.65, "lon": -79.38 },
                  "to": { "stopId": "FAR", "name": "Far Away", "lat": 43.7, "lon": -79.38 },
                  "departAt": "2026-12-09T08:00:30-05:00", "arriveAt": "2026-12-09T08:20:00-05:00"
                },
                {
                  "mode": "walk", "distanceMeters": 144.5534,
                  "from": { "stopId": "FAR", "name": "Far Away", "lat": 43.7, "lon": -79.38 },
                  "to": { "stopId": null, "name": null, "lat": 43.701, "lon": -79.38 },
                  "departAt": "2026-12-09T08:20:00-05:00", "arriveAt": "2026-12-09T08:21:48-05:00"
                }
              ]
            }]
            """);
        Assert.Equal(Flatten(expected), Flatten(journeys));
    }

    [Fact]
    public async Task Returns_an_empty_list_when_there_is_no_route()
    {
        await ImportAndWaitAsync();

        // Nothing runs on a Saturday
        var response = await _client.GetAsync($"/api/transit/route?{Points}&departAt=2026-12-12T08:00", CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync(CancellationToken));
    }

    [Theory]
    [InlineData("", "fromLat must be a number from -90 to 90.")]
    [InlineData("fromLat=91&fromLon=-79.38&toLat=43.7&toLon=-79.38&departAt=2026-12-09T08:00", "fromLat must be a number from -90 to 90.")]
    [InlineData("fromLat=43.65&fromLon=x&toLat=43.7&toLon=-79.38&departAt=2026-12-09T08:00", "fromLon must be a number from -180 to 180.")]
    [InlineData("fromLat=43.65&fromLon=-79.38&toLat=NaN&toLon=-79.38&departAt=2026-12-09T08:00", "toLat must be a number from -90 to 90.")]
    [InlineData("fromLat=43.65&fromLon=-79.38&toLat=43.7&departAt=2026-12-09T08:00", "toLon must be a number from -180 to 180.")]
    [InlineData(Points, "departAt must be a local time in Toronto without an offset, such as 2026-12-09T08:00.")]
    [InlineData(Points + "&departAt=08:00", "departAt must be a local time in Toronto without an offset, such as 2026-12-09T08:00.")]
    [InlineData(Points + "&departAt=2026-12-09T08:00Z", "departAt must be a local time in Toronto without an offset, such as 2026-12-09T08:00.")]
    [InlineData(Points + "&departAt=2026-10-31T23:59", "departAt must be from 2026-11-01 to 2027-01-01, the dates in the imported timetable.")]
    [InlineData(Points + "&departAt=2027-01-02T01:11", "departAt must be from 2026-11-01 to 2027-01-01, the dates in the imported timetable.")]
    [InlineData(Points + "&departAt=0001-01-01T00:00", "departAt must be from 2026-11-01 to 2027-01-01, the dates in the imported timetable.")]
    [InlineData(Points + "&departAt=9999-12-31T23:59", "departAt must be from 2026-11-01 to 2027-01-01, the dates in the imported timetable.")]
    public async Task Rejects_bad_input(string query, string error)
    {
        await ImportAndWaitAsync();

        await AssertBadRequestAsync(query, error);
    }

    [Fact]
    public async Task Rejects_a_time_the_clocks_skip()
    {
        await ImportAndWaitAsync(("calendar.txt", TinyFeed.Read("calendar.txt").Replace("20261231", "20270331", StringComparison.Ordinal)));

        await AssertBadRequestAsync($"{Points}&departAt=2027-03-14T02:30", "departAt does not exist: the clocks skip that hour.");
    }

    [Fact]
    public async Task Accepts_the_night_after_the_last_date_while_its_trips_run()
    {
        await ImportAndWaitAsync();

        // The last trip of 1 January arrives at 25:10
        var response = await _client.GetAsync($"/api/transit/route?{Points}&departAt=2027-01-02T01:10", CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Says_so_when_nothing_has_been_imported()
    {
        var response = await _client.GetAsync($"/api/transit/route?{Points}&departAt=2026-12-09T08:00", CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("import-gtfs", (await response.Content.ReadFromJsonAsync<ErrorResponse>(CancellationToken))!.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Switches_to_a_new_feed_while_the_old_one_stays_usable()
    {
        await ImportAndWaitAsync();
        var oldRouter = Timetables.Router!;

        await ImportAndWaitAsync(("stop_times.txt", TinyFeed.Read("stop_times.txt").Replace("08:20:00,08:20:00", "08:30:00,08:30:00", StringComparison.Ordinal)));

        Assert.NotSame(oldRouter, Timetables.Router);
        Assert.Equal((30, 20), (ArrivalMinute(Timetables.Router!), ArrivalMinute(oldRouter)));
    }

    private async Task AssertBadRequestAsync(string query, string error)
    {
        var response = await _client.GetAsync($"/api/transit/route?{query}", CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (await response.Content.ReadFromJsonAsync<ErrorResponse>(CancellationToken))!.Error);
    }

    private static int ArrivalMinute(RaptorRouter router)
    {
        Assert.True(router.Timetable.TryFromLocal(new DateTime(2026, 12, 9, 8, 0, 0), out var time));
        return Assert.Single(router.FindJourneys(new GeoPoint(43.65, -79.38), new GeoPoint(43.7, -79.38), time)).ArriveAt.Minute;
    }

    /// <summary>Imports like the worker does, without telling the API, and waits until the API has noticed.</summary>
    private async Task ImportAndWaitAsync(params (string FileName, string? Content)[] changes)
    {
        var before = Timetables.Router;
        using var feed = TinyFeed.Create(changes);
        using var file = await feed.OpenAsync(CancellationToken);
        var importer = new GtfsImporter(
            _factory.Services.GetRequiredService<NpgsqlDataSource>(), TimeProvider.System, NullLogger<GtfsImporter>.Instance);
        await importer.ImportAsync(file, force: false, CancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (Timetables.Router == before)
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    /// <summary>"path: value" lines in a fixed order, with numbers rounded, so that a failure shows the difference.</summary>
    private static List<string> Flatten(JsonElement element, string path = "") => element.ValueKind switch
    {
        JsonValueKind.Object => [.. element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).SelectMany(p => Flatten(p.Value, $"{path}.{p.Name}"))],
        JsonValueKind.Array => [.. element.EnumerateArray().SelectMany((item, index) => Flatten(item, $"{path}[{index}]"))],
        JsonValueKind.Number => [FormattableString.Invariant($"{path}: {Math.Round(element.GetDouble(), 3)}")],
        _ => [$"{path}: {element}"],
    };
}
