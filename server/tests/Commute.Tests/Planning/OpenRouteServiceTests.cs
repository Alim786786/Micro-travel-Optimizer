using System.Net;
using Commute.Core.Planning;
using Commute.Core.Transit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Commute.Tests.Planning;

public sealed class OpenRouteServiceTests
{
    private static readonly GeoPoint[] Points = [new(43.65, -79.38), new(43.68, -79.34)];

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Asks_once_for_all_pairs_of_points()
    {
        string? authorization = null;
        var internet = new FakeInternet(request =>
        {
            authorization = request.Headers.GetValues("Authorization").Single();
            return FakeInternet.Json("""{ "durations": [[0, 600.5], [null, 0]], "distances": [[0, 5200], [null, 0]] }""");
        });
        await using var factory = new CommuteApiFactory(internet: internet);
        var router = GetRouter(factory, key: "test-key");

        var trips = await router.GetMatrixAsync(StreetProfile.Drive, Points, CancellationToken);
        await router.GetMatrixAsync(StreetProfile.Drive, [.. Points.Reverse()], CancellationToken);

        Assert.Equal(new StreetTrip(600.5, 5200, IsEstimated: false), trips[0, 1]);
        Assert.Null(trips[1, 0].Seconds);
        Assert.Equal("test-key", authorization);
        var request = Assert.Single(internet.Requests);
        Assert.Equal("https://api.openrouteservice.org/v2/matrix/driving-car", request.Uri.AbsoluteUri);
        Assert.Equal("""{"locations":[[-79.38,43.65],[-79.34,43.68]],"metrics":["duration","distance"]}""", request.Body);
    }

    [Theory]
    [InlineData("test-key", 1)]
    [InlineData("", 0)]
    public async Task Estimates_when_it_fails_or_there_is_no_key(string key, int requests)
    {
        var internet = new FakeInternet(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        await using var factory = new CommuteApiFactory(internet: internet);
        var router = GetRouter(factory, key);

        var walk = await router.GetMatrixAsync(StreetProfile.Walk, Points, CancellationToken);
        var drive = await router.GetMatrixAsync(StreetProfile.Drive, Points, CancellationToken);

        Assert.True(walk[0, 1].IsEstimated);
        Assert.True(drive[0, 1].Seconds < walk[0, 1].Seconds);

        // After a failure it isn't asked again for a while
        Assert.Equal(requests, internet.Requests.Count);
    }

    private static IStreetRouter GetRouter(CommuteApiFactory factory, string key) =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("ORS_API_KEY", key)).Services.GetRequiredService<IStreetRouter>();
}
