using System.Net;
using Commute.Infrastructure.Persistence;
using Commute.Infrastructure.Realtime;
using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TransitRealtime;

namespace Commute.Tests;

public sealed class VehicleTests(PostgisFixture postgis) : IClassFixture<PostgisFixture>
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public void Reads_vehicles_with_a_position()
    {
        var noPosition = Vehicle("no-position", "08:00");
        noPosition.Vehicle.Position = null;
        var noId = Vehicle("no-id", "08:00");
        noId.Vehicle.Vehicle = null;
        var noGps = Vehicle("no-gps", "08:00");
        (noGps.Vehicle.Position.Latitude, noGps.Vehicle.Position.Longitude) = (0, 0);
        var noTime = Vehicle("no-time", "08:00");
        noTime.Vehicle.ClearTimestamp();
        var message = Feed(
            "08:01", Vehicle("bus", "08:00", "T1"), Vehicle("parked", "08:00"), noPosition, noId, noGps, noTime,
            Vehicle("twice", "08:00", "new"), Vehicle("twice", "07:59", "old"));

        var vehicles = VehicleFeedReader.Read(message, TestClock.At("08:01"));

        Assert.Equal(["bus", "parked", "no-time", "twice"], vehicles.Select(vehicle => vehicle.VehicleId));
        Assert.Equal(new VehicleSighting("bus", 43.5, -79.25, 90, "T1", "9", TestClock.At("08:00").ToUniversalTime()), vehicles[0]);
        Assert.Equal((null, null), (vehicles[1].TripId, vehicles[1].RouteId));
        Assert.Equal(TestClock.At("08:01"), vehicles[2].Timestamp);
        Assert.Equal("new", vehicles[3].TripId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Keeps_the_last_position_until_a_vehicle_is_gone()
    {
        var clock = new TestClock("08:01");
        var database = await postgis.CreateDatabaseAsync();
        await using var api = new CommuteApiFactory(database, clock: clock);
        using var client = api.CreateClient();
        var answer = Feed("08:01", Vehicle("moves", "08:00"), Vehicle("leaves", "08:00", "T1"));

        // Only the vehicles' site works, and it needs no timetable
        using var worker = LiveWorker.Start(database, clock, new FakeInternet(request => request.RequestUri!.Host == "vehicles.test"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Volatile.Read(ref answer).ToByteArray()) }
            : throw new HttpRequestException("Down")));
        await WaitForAsync(vehicles => vehicles.Count == 2);

        // An older position doesn't replace a newer one
        var moved = Vehicle("moves", "08:14");
        moved.Vehicle.Position.Latitude = 43.75f;
        Volatile.Write(ref answer, Feed("08:14", moved, Vehicle("leaves", "07:59", "older")));
        clock.Advance(TimeSpan.FromMinutes(13));
        await WaitForAsync(vehicles => vehicles.Any(vehicle => vehicle is { VehicleId: "moves", Position.Y: 43.75 }));
        Assert.Contains(await ReadAsync(), vehicle => vehicle is { VehicleId: "leaves", TripId: "T1", RouteId: "9", Bearing: 90, Position: { X: -79.25, SRID: 4326 } });

        Volatile.Write(ref answer, Feed("08:16", moved));
        clock.Advance(TimeSpan.FromMinutes(2));
        await WaitForAsync(vehicles => vehicles is [{ VehicleId: "moves" }]);
        await worker.StopAsync(CancellationToken);

        Task WaitForAsync(Func<List<LiveVehicle>, bool> condition) => LiveWorker.WaitUntilAsync(async () => condition(await ReadAsync()));

        async Task<List<LiveVehicle>> ReadAsync()
        {
            using var scope = api.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<CommuteDbContext>().LiveVehicles.AsNoTracking().ToListAsync(CancellationToken);
        }
    }

    private static FeedMessage Feed(string time, params FeedEntity[] vehicles) => new()
    {
        Header = new FeedHeader { GtfsRealtimeVersion = "2.0", Timestamp = (ulong)TestClock.At(time).ToUnixTimeSeconds() },
        Entity = { vehicles },
    };

    private static FeedEntity Vehicle(string id, string time, string? trip = null) => new()
    {
        Id = id,
        Vehicle = new VehiclePosition
        {
            Vehicle = new VehicleDescriptor { Id = id },
            Position = new Position { Latitude = 43.5f, Longitude = -79.25f, Bearing = 90 },
            Timestamp = (ulong)TestClock.At(time).ToUnixTimeSeconds(),
            Trip = trip is null ? null : new TripDescriptor { TripId = trip, RouteId = "9" },
        },
    };
}
