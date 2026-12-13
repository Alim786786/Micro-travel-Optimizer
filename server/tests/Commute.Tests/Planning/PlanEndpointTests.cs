using System.Net;
using System.Net.Http.Json;
using System.Text;
using Commute.Api.Endpoints;
using Commute.Core.Contracts;

namespace Commute.Tests.Planning;

/// <summary>Posts plans to the API, with the feed in Fixtures/tiny-gtfs and a made-up Nominatim.</summary>
[Trait("Category", "Integration")]
public sealed class PlanEndpointTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Plans_a_trip_from_names_to_rides_with_their_lines()
    {
        var internet = new FakeInternet(_ => FakeInternet.Json("""[{ "lat": "43.701", "lon": "-79.38", "name": "The Library", "display_name": "The Library" }]"""));
        await using var factory = new CommuteApiFactory(await postgis.CreateDatabaseAsync(), internet);
        using var client = factory.CreateClient();
        await factory.ImportAndWaitAsync(CancellationToken);

        // First Station comes from the feed, the library from Nominatim
        var response = await PostAsync(client, """
            { "constraints": { "origin": { "name": "First Station" }, "date": "2026-12-09", "start_after": "07:50",
              "stops": [{ "name": "Library", "service_min": 30 }], "preferences": { "modePriority": ["transit"] } } }
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<PlanWithAlternatives>(ContractJson.Options, CancellationToken))!;
        var leg = Assert.Single(result.Plan.Legs);
        Assert.Equal(("First Station", "The Library"), (leg.From.Address, leg.To.Address));

        // Trip T1 leaves at 08:00:30 and arrives at 08:20. The walk of 108 s at the end is rounded up
        Assert.Equal(("08:00", "08:22", 22), (leg.DepartTime, leg.ArriveTime, leg.Minutes));
        Assert.Equal(["transit 08:00-08:20", "walk 08:20-08:22"], leg.Steps!.Select(step => $"{step.Mode.ToString().ToLowerInvariant()} {step.DepartTime}-{step.ArriveTime}"));
        Assert.Equal("#D5C82B", leg.Steps![0].Route!.Color);
        Assert.Equal([[-79.38, 43.65], [-79.38, 43.653], [-79.38, 43.7]], leg.Steps[0].Geometry!);
        Assert.Null(leg.Steps[1].Geometry);
        Assert.Null(result.FeasibilityNotes);
    }

    [Fact]
    public async Task Plans_without_a_database_a_feed_or_the_internet()
    {
        await using var factory = new CommuteApiFactory();
        using var client = factory.CreateClient();

        var response = await PostAsync(client, """
            { "constraints": { "origin": { "name": "Home", "lat": 43.65, "lon": -79.38 }, "start_after": "12:00",
              "stops": [{ "name": "Library", "lat": 43.7, "lon": -79.38 }, { "name": "No Frills" }] } }
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<PlanWithAlternatives>(ContractJson.Options, CancellationToken))!;
        Assert.True(Assert.Single(result.Plan.Legs).Estimated);
        Assert.Contains(result.FeasibilityNotes!, note => note.StartsWith("Couldn't look up No Frills", StringComparison.Ordinal));
        Assert.Contains(result.FeasibilityNotes!, note => note.StartsWith("No TTC timetable is loaded", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "The request must be JSON like { \"constraints\": { \"stops\": [{ \"name\": \"Union Station\" }] } }.")]
    [InlineData("null", "constraints is missing.")]
    [InlineData("{}", "The request must be JSON like { \"constraints\": { \"stops\": [{ \"name\": \"Union Station\" }] } }.")]
    [InlineData("""{ "constraints": { "stops": [{ "name": "A", "by": "bicycle" }] } }""", "constraints.stops[0].by is missing a required field or not valid.")]
    [InlineData("""{ "constraints": { "stops": [], "start_after": "2:40 PM" } }""", "start_after must be a time from 00:00 to 23:59, such as 14:40.")]
    public async Task Explains_what_is_wrong_with_a_request(string json, string error)
    {
        await using var factory = new CommuteApiFactory();
        using var client = factory.CreateClient();

        var response = await PostAsync(client, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (await response.Content.ReadFromJsonAsync<ErrorResponse>(CancellationToken))!.Error);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string json) =>
        client.PostAsync("/api/plan", new StringContent(json, Encoding.UTF8, "application/json"), CancellationToken);
}
