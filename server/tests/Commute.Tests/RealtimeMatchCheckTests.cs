using Commute.Infrastructure.Gtfs;
using Commute.Infrastructure.Realtime;
using TransitRealtime;
using Relationship = TransitRealtime.TripDescriptor.Types.ScheduleRelationship;

namespace Commute.Tests;

public sealed class RealtimeMatchCheckTests
{
    [Fact]
    public async Task Counts_matches_and_notices_stop_ids_that_mean_a_different_stop()
    {
        var snapshot = new FeedMessage
        {
            Header = new FeedHeader { GtfsRealtimeVersion = "2.0" },
            Entity =
            {
                // Both stop IDs exist, but T1 calls at B, not C, at sequence 2
                TripUpdate("T1", "9", Relationship.Scheduled, (1, "A"), (2, "C")),
                TripUpdate("UNKNOWN", "10", Relationship.Scheduled, (1, "A")),
                TripUpdate("-1", "77", Relationship.New, (1, "Z")),
                new FeedEntity
                {
                    Id = "bus",
                    Vehicle = new VehiclePosition { Trip = new TripDescriptor { TripId = "T1" }, CurrentStopSequence = 3, StopId = "FAR" },
                },
                new FeedEntity { Id = "parked", Vehicle = new VehiclePosition() },
            },
        };
        using var feed = TinyFeed.Create();
        using var archive = new GtfsArchive(feed.ZipPath);

        var check = await RealtimeMatchCheck.LoadAsync(archive, [snapshot], TestContext.Current.CancellationToken);
        var match = check.Compare(snapshot);

        Assert.Equal(new MatchCount(1, 2), match.ScheduledTrips);
        Assert.Equal(new MatchCount(0, 1), match.AddedTrips);
        Assert.Equal(new MatchCount(2, 3), match.Routes);
        Assert.Equal(new MatchCount(4, 5), match.StopIds);
        Assert.Equal(new MatchCount(2, 3), match.StopsInPlace);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2027, 1, 1)), check.ServiceDates);
    }

    private static FeedEntity TripUpdate(
        string tripId,
        string routeId,
        Relationship relationship,
        params (uint Sequence, string StopId)[] stops)
    {
        var update = new TripUpdate
        {
            Trip = new TripDescriptor { TripId = tripId, RouteId = routeId, ScheduleRelationship = relationship },
        };
        update.StopTimeUpdate.AddRange(stops.Select(stop =>
            new TripUpdate.Types.StopTimeUpdate { StopSequence = stop.Sequence, StopId = stop.StopId }));
        return new FeedEntity { Id = tripId, TripUpdate = update };
    }
}
