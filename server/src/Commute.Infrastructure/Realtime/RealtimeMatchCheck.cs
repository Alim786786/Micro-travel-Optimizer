using Commute.Infrastructure.Gtfs;
using TransitRealtime;

namespace Commute.Infrastructure.Realtime;

public readonly record struct MatchCount(int Matched, int Total)
{
    public override string ToString() => Total == 0 ? "-" : $"{Matched}/{Total} ({100.0 * Matched / Total:F1}%)";
}

/// <param name="ScheduledTrips">Trips the snapshot says are running to schedule. These should all match.</param>
/// <param name="AddedTrips">Trips added on the day, which a static feed isn't expected to contain.</param>
/// <param name="StopIds">Stop IDs that exist in the static feed, possibly as a different stop.</param>
/// <param name="StopsInPlace">
/// Stop updates whose stop is also the static feed's stop at that position of that trip. This is the number to
/// trust: two TTC feeds reuse the same stop IDs for different stops.
/// </param>
public sealed record RealtimeMatch(
    MatchCount ScheduledTrips,
    MatchCount AddedTrips,
    MatchCount Routes,
    MatchCount StopIds,
    MatchCount StopsInPlace);

/// <summary>Measures how well the IDs in GTFS-Realtime snapshots match a static feed.</summary>
public sealed class RealtimeMatchCheck
{
    private readonly HashSet<string> _routes = [];
    private readonly HashSet<string> _trips = [];
    private readonly HashSet<string> _stops = [];

    // Only for trips in the snapshots; the full table has millions of rows
    private readonly Dictionary<(string TripId, uint Sequence), string> _stopAt = [];

    private RealtimeMatchCheck()
    {
    }

    /// <summary>First and last service date in the static feed.</summary>
    public (DateOnly Start, DateOnly End)? ServiceDates { get; private set; }

    public static async Task<RealtimeMatchCheck> LoadAsync(
        GtfsArchive archive,
        IEnumerable<FeedMessage> snapshots,
        CancellationToken cancellationToken)
    {
        var check = new RealtimeMatchCheck();

        await foreach (var row in archive.ReadAsync("routes.txt", cancellationToken))
        {
            check._routes.Add(row.RequiredText("route_id"));
        }

        await foreach (var row in archive.ReadAsync("trips.txt", cancellationToken))
        {
            check._trips.Add(row.RequiredText("trip_id"));
        }

        await foreach (var row in archive.ReadAsync("stops.txt", cancellationToken))
        {
            check._stops.Add(row.RequiredText("stop_id"));
        }

        await foreach (var row in archive.ReadAsync("calendar.txt", cancellationToken))
        {
            check.AddServiceDates(row.RequiredDate("start_date"), row.RequiredDate("end_date"));
        }

        await foreach (var row in archive.ReadAsync("calendar_dates.txt", cancellationToken))
        {
            if (row.RequiredInteger("exception_type") == 1)
            {
                check.AddServiceDates(row.RequiredDate("date"), row.RequiredDate("date"));
            }
        }

        var liveTrips = snapshots.SelectMany(Trips).Select(trip => trip.TripId).ToHashSet();
        await foreach (var row in archive.ReadAsync("stop_times.txt", cancellationToken))
        {
            var tripId = row.RequiredText("trip_id");
            if (liveTrips.Contains(tripId))
            {
                check._stopAt[(tripId, (uint)row.RequiredInteger("stop_sequence"))] = row.RequiredText("stop_id");
            }
        }

        return check;
    }

    public RealtimeMatch Compare(FeedMessage snapshot)
    {
        var trips = Trips(snapshot).ToList();
        var scheduled = trips.Where(IsScheduled).Select(trip => trip.TripId).Distinct().ToList();
        var added = trips.Where(trip => !IsScheduled(trip)).Select(trip => trip.TripId).Distinct().ToList();
        var routes = trips.Where(trip => trip.HasRouteId).Select(trip => trip.RouteId).Distinct().ToList();
        var calls = Calls(snapshot).ToList();
        var placedCalls = calls
            .Where(call => call.TripId is not null && call.Sequence is not null && _trips.Contains(call.TripId))
            .ToList();

        return new RealtimeMatch(
            Count(scheduled, _trips.Contains),
            Count(added, _trips.Contains),
            Count(routes, _routes.Contains),
            Count(calls, call => _stops.Contains(call.StopId)),
            Count(placedCalls, call => _stopAt.GetValueOrDefault((call.TripId!, call.Sequence!.Value)) == call.StopId));
    }

    private static bool IsScheduled(TripDescriptor trip) =>
        trip.ScheduleRelationship == TripDescriptor.Types.ScheduleRelationship.Scheduled;

    private static IEnumerable<TripDescriptor> Trips(FeedMessage snapshot) => snapshot.Entity
        .Select(entity => entity.TripUpdate?.Trip ?? entity.Vehicle?.Trip)
        .OfType<TripDescriptor>()
        .Where(trip => trip.HasTripId);

    /// <summary>Every stop a trip update or vehicle mentions.</summary>
    private static IEnumerable<(string? TripId, uint? Sequence, string StopId)> Calls(FeedMessage snapshot)
    {
        foreach (var entity in snapshot.Entity)
        {
            if (entity.TripUpdate is { } update)
            {
                foreach (var stop in update.StopTimeUpdate.Where(stop => stop.HasStopId))
                {
                    yield return (update.Trip.TripId, stop.HasStopSequence ? stop.StopSequence : null, stop.StopId);
                }
            }
            else if (entity.Vehicle is { HasStopId: true } vehicle)
            {
                yield return (
                    vehicle.Trip?.TripId,
                    vehicle.HasCurrentStopSequence ? vehicle.CurrentStopSequence : null,
                    vehicle.StopId);
            }
        }
    }

    private static MatchCount Count<T>(IReadOnlyCollection<T> items, Func<T, bool> matches) =>
        new(items.Count(matches), items.Count);

    private void AddServiceDates(DateOnly start, DateOnly end) => ServiceDates = ServiceDates is { } dates
        ? (start < dates.Start ? start : dates.Start, end > dates.End ? end : dates.End)
        : (start, end);
}
