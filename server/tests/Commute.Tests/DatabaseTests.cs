using System.Net;
using Commute.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;

namespace Commute.Tests;

[Trait("Category", "Integration")]
public sealed class DatabaseTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    [Fact]
    public async Task Startup_applies_every_migration_and_health_passes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new CommuteApiFactory(postgis.ConnectionString);
        using var client = factory.CreateClient();

        var health = await client.GetAsync("/health", cancellationToken);

        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CommuteDbContext>();
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.NotEmpty(await dbContext.Database.GetAppliedMigrationsAsync(cancellationToken));
        Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync(cancellationToken));
    }

    [Fact]
    public async Task Postgis_geometry_round_trips_through_NetTopologySuite()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new CommuteApiFactory(postgis.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CommuteDbContext>();

        var unionStation = await dbContext.Database
            .SqlQuery<Point>($"""SELECT ST_SetSRID(ST_MakePoint(-79.3806, 43.6453), 4326) AS "Value" """)
            .SingleAsync(cancellationToken);

        Assert.Equal(4326, unionStation.SRID);
        Assert.Equal(-79.3806, unionStation.X, precision: 6);
        Assert.Equal(43.6453, unionStation.Y, precision: 6);
    }
}
