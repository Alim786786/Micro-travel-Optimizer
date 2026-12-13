using System.Net;
using System.Net.Http.Json;
using Commute.Api.Endpoints;

namespace Commute.Tests;

public sealed class EndpointTests
{
    [Fact]
    public async Task Version_works_while_the_database_is_down()
    {
        await using var factory = new CommuteApiFactory();
        using var client = factory.CreateClient();

        var version = await client.GetFromJsonAsync<VersionResponse>(
            "/api/version", TestContext.Current.CancellationToken);

        Assert.NotNull(version);
        Assert.Equal("commute-api", version.Name);
        Assert.Equal("0.1.0", version.Version);
        Assert.StartsWith(".NET 10.", version.Framework);
    }

    [Fact]
    public async Task Health_fails_but_alive_passes_while_the_database_is_down()
    {
        await using var factory = new CommuteApiFactory();
        using var client = factory.CreateClient();

        var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
    }

    [Fact]
    public async Task Routing_says_that_no_timetable_is_loaded_while_the_database_is_down()
    {
        await using var factory = new CommuteApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            "/api/transit/route?fromLat=43.65&fromLon=-79.38&toLat=43.7&toLon=-79.38&departAt=2026-12-09T08:00",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ErrorResponse>(TestContext.Current.CancellationToken);
        Assert.Contains("import-gtfs", body!.Error, StringComparison.Ordinal);
    }
}
