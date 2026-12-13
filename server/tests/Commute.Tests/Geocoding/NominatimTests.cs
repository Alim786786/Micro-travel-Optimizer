using System.Diagnostics;
using System.Net;
using Commute.Core.Geocoding;
using Commute.Core.Transit;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Commute.Tests.Geocoding;

[Trait("Category", "Integration")]
public sealed class NominatimTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    private const string OneResult = """
        [{ "lat": "43.6673", "lon": "-79.3783", "name": "Jarvis Collegiate Institute", "display_name": "Jarvis Collegiate Institute, 495, Jarvis Street, Toronto",
           "address": { "amenity": "Jarvis Collegiate Institute", "house_number": "495", "road": "Jarvis Street" } }]
        """;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Finds_a_place_and_says_who_is_asking()
    {
        var internet = new FakeInternet(_ => FakeInternet.Json(OneResult));
        await using var factory = await CreateFactoryAsync(internet);

        var result = await FindAsync(factory, "Jarvis  Collegiate & Co");

        Assert.Equal(new KnownPlace("Jarvis Collegiate Institute, 495 Jarvis Street", new GeoPoint(43.6673, -79.3783)), Assert.Single(result.Places));
        var request = Assert.Single(internet.Requests);
        Assert.StartsWith("https://nominatim.openstreetmap.org/search?", request.Uri.AbsoluteUri, StringComparison.Ordinal);
        Assert.EndsWith("&q=jarvis%20collegiate%20%26%20co", request.Uri.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal("MicroCommuteOptimizer/0.1 (+https://github.com/Alim786786/Micro-travel-Optimizer)", request.UserAgent);
    }

    [Fact]
    public async Task A_street_without_the_house_number_is_not_the_address()
    {
        // What Nominatim really answers to this: it doesn't know the number
        var internet = new FakeInternet(_ => FakeInternet.Json(
            """
            [{ "lat": "43.7514", "lon": "-79.4051", "name": "", "display_name": "285, Old Yonge Street", "address": { "house_number": "285", "road": "Old Yonge Street" } },
             { "lat": "43.7091", "lon": "-79.3988", "name": "Yonge Street", "display_name": "Yonge Street, North Toronto", "address": { "road": "Yonge Street" } }]
            """));
        await using var factory = await CreateFactoryAsync(internet);

        var result = await FindAsync(factory, "285 Yonge St");

        Assert.True(result.IsAvailable);
        Assert.Empty(result.Places);
    }

    [Fact]
    public async Task Places_that_only_used_to_have_the_name_come_second()
    {
        const string Renamed = """{ "lat": "43.6572", "lon": "-79.3815", "name": "Dave's Hot Chicken", "display_name": "" }""";
        const string Current = """{ "lat": "43.66", "lon": "-79.39", "name": "7-Eleven", "display_name": "" }""";
        await using var both = await CreateFactoryAsync(new FakeInternet(_ => FakeInternet.Json($"[{Renamed}, {Current}]")));
        await using var renamed = await CreateFactoryAsync(new FakeInternet(_ => FakeInternet.Json($"[{Renamed}]")));

        Assert.Equal("7-Eleven", Assert.Single((await FindAsync(both, "7-eleven")).Places).Label);
        Assert.Equal("Dave's Hot Chicken", Assert.Single((await FindAsync(renamed, "7-eleven")).Places).Label);
    }

    [Fact]
    public async Task Asks_only_once_even_after_a_restart()
    {
        var internet = new FakeInternet(_ => FakeInternet.Json(OneResult));
        var database = await postgis.CreateDatabaseAsync();
        await using (var first = new CommuteApiFactory(database, internet))
        {
            await FindAsync(first, "Jarvis Collegiate");
        }

        await using var second = new CommuteApiFactory(database, internet);
        var result = await FindAsync(second, " jarvis collegiate ");

        Assert.Equal("Jarvis Collegiate Institute, 495 Jarvis Street", Assert.Single(result.Places).Label);
        Assert.Single(internet.Requests);
    }

    [Theory]
    [InlineData("[]", 6, 1)]
    [InlineData("[]", 8, 2)]
    [InlineData(OneResult, 8, 1)]
    [InlineData(OneResult, 181, 2)]
    public async Task Asks_again_after_a_week_if_nothing_was_found_and_otherwise_after_half_a_year(string answer, int days, int requests)
    {
        var internet = new FakeInternet(_ => FakeInternet.Json(answer));
        await using var factory = await CreateFactoryAsync(internet);
        await FindAsync(factory, "somewhere");

        await using var command = factory.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand(
            $"UPDATE geocoding.lookups SET looked_up_at = looked_up_at - interval '{days} days'");
        await command.ExecuteNonQueryAsync(CancellationToken);
        await FindAsync(factory, "somewhere");

        Assert.Equal(requests, internet.Requests.Count);
    }

    [Fact]
    public async Task A_failure_is_not_remembered_as_an_unknown_place()
    {
        var internet = new FakeInternet(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        await using var factory = await CreateFactoryAsync(internet);

        Assert.False((await FindAsync(factory, "somewhere")).IsAvailable);

        await using var command = factory.Services.GetRequiredService<NpgsqlDataSource>().CreateCommand("SELECT count(*) FROM geocoding.lookups");
        Assert.Equal(0L, await command.ExecuteScalarAsync(CancellationToken));

        // Nor is the next search sent right away
        Assert.False((await FindAsync(factory, "somewhere else")).IsAvailable);
        Assert.Single(internet.Requests);
    }

    [Fact]
    public async Task Waits_between_requests_including_retries()
    {
        var answers = 0;
        var internet = new FakeInternet(_ => Interlocked.Increment(ref answers) == 2
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : FakeInternet.Json(OneResult))
        {
            MinInterval = TimeSpan.FromMilliseconds(400),
        };
        await using var factory = await CreateFactoryAsync(internet);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => FindAsync(factory, $"place {i}")));

        Assert.All(results, result => Assert.True(result.IsAvailable));
        var times = internet.Requests.Select(request => request.Timestamp).ToArray();
        Assert.Equal(6, times.Length);
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.InRange(
            Stopwatch.GetElapsedTime(pair.First, pair.Second), internet.MinInterval - TimeSpan.FromMilliseconds(20), TimeSpan.MaxValue));
    }

    [Fact]
    public async Task Works_without_a_database()
    {
        await using var factory = new CommuteApiFactory(internet: new FakeInternet(_ => FakeInternet.Json(OneResult)));

        Assert.Single((await FindAsync(factory, "Jarvis Collegiate")).Places);
    }

    private async Task<CommuteApiFactory> CreateFactoryAsync(FakeInternet internet) => new(await postgis.CreateDatabaseAsync(), internet);

    private static Task<GeocodeResult> FindAsync(CommuteApiFactory factory, string text) =>
        factory.Services.GetRequiredService<IGeocoder>().FindAsync(text, CancellationToken);
}
