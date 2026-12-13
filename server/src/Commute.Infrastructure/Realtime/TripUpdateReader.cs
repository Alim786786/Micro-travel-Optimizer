using System.Globalization;
using Commute.Core.Transit.Live;
using TransitRealtime;
using TripRelationship = TransitRealtime.TripDescriptor.Types.ScheduleRelationship;
using StopRelationship = TransitRealtime.TripUpdate.Types.StopTimeUpdate.Types.ScheduleRelationship;

namespace Commute.Infrastructure.Realtime;

/// <summary>Reads the trips of a GTFS-Realtime feed.</summary>
public static class TripUpdateReader
{
    public static DateTimeOffset GetTimestamp(FeedMessage message) =>
        DateTimeOffset.FromUnixTimeSeconds((long)Math.Min(message.Header.Timestamp, uint.MaxValue));

    public static List<PredictedTrip> Read(FeedMessage message) =>
    [
        .. message.Entity
            .Select(entity => entity.TripUpdate)
            .Where(update => update?.Trip is { HasTripId: true })
            .Select(update => new PredictedTrip(
                update.Trip.TripId,
                GetStatus(update.Trip),
                DateOnly.TryParseExact(update.Trip.StartDate, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
                [.. update.StopTimeUpdate.Where(stop => stop.HasStopSequence).Select(ReadStop)])),
    ];

    private static PredictedTripStatus GetStatus(TripDescriptor trip) => trip.ScheduleRelationship switch
    {
        TripRelationship.Scheduled => PredictedTripStatus.Scheduled,
        TripRelationship.Canceled or TripRelationship.Deleted => PredictedTripStatus.Cancelled,
        _ => PredictedTripStatus.Added,
    };

    private static PredictedStop ReadStop(TripUpdate.Types.StopTimeUpdate stop)
    {
        // Skipped stops and those without data can't have a time
        var hasTimes = stop.ScheduleRelationship == StopRelationship.Scheduled;
        return new PredictedStop(
            (int)Math.Min(stop.StopSequence, int.MaxValue),
            stop.HasStopId ? stop.StopId : null,
            hasTimes ? ReadTime(stop.Arrival) : null,
            hasTimes ? ReadTime(stop.Departure) : null);
    }

    private static DateTimeOffset? ReadTime(TripUpdate.Types.StopTimeEvent? stopEvent) =>
        stopEvent is { HasTime: true, Time: > 0 and <= uint.MaxValue } ? DateTimeOffset.FromUnixTimeSeconds(stopEvent.Time) : null;
}
