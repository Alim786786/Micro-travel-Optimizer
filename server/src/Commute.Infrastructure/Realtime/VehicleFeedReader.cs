using Microsoft.Extensions.Options;
using TransitRealtime;

namespace Commute.Infrastructure.Realtime;

/// <param name="Bearing">Degrees clockwise from north.</param>
/// <param name="TripId">Null for a vehicle that isn't on a trip, like <paramref name="RouteId"/>.</param>
/// <param name="Timestamp">When the vehicle was there.</param>
public sealed record VehicleSighting(
    string VehicleId, double Lat, double Lon, float? Bearing, string? TripId, string? RouteId, DateTimeOffset Timestamp);

/// <summary>Stores where the buses and streetcars are. The TTC doesn't publish this for the subway.</summary>
internal sealed class VehicleFeedReader(VehicleStore store, IOptions<RealtimeOptions> options) : ILiveFeedReader
{
    public const string FeedName = "Vehicles";

    private DateTimeOffset _timestamp;

    public string Name => FeedName;
    public string? Url => options.Value.VehiclesUrl;
    public TimeSpan Interval => options.Value.PollInterval;
    public bool IsReady => true;

    public async Task<PollResult> StoreAsync(FeedMessage message, DateTimeOffset timestamp, CancellationToken cancellationToken)
    {
        if (timestamp <= _timestamp)
        {
            return PollResult.Unchanged;
        }

        var vehicles = Read(message, timestamp);
        if (vehicles.Count == 0)
        {
            return PollResult.Empty;
        }

        await store.SaveAsync(vehicles, cancellationToken);
        _timestamp = timestamp;
        return PollResult.Stored;
    }

    /// <remarks>
    /// Leaves out the stop, because its ID belongs to another timetable than ours (see docs/data-sources.md).
    /// </remarks>
    /// <param name="timestamp">For vehicles without a time of their own.</param>
    public static List<VehicleSighting> Read(FeedMessage message, DateTimeOffset timestamp) =>
    [
        .. message.Entity
            .Select(entity => entity.Vehicle)
            .Where(vehicle => vehicle is { Vehicle.HasId: true, Position: { } position } && IsOnEarth(position))
            .Select(vehicle => new VehicleSighting(
                vehicle.Vehicle.Id,
                vehicle.Position.Latitude,
                vehicle.Position.Longitude,
                vehicle.Position.HasBearing ? vehicle.Position.Bearing : null,
                vehicle.Trip is { HasTripId: true } trip ? trip.TripId : null,
                vehicle.Trip is { HasRouteId: true } route ? route.RouteId : null,
                vehicle is { HasTimestamp: true, Timestamp: <= uint.MaxValue }
                    ? DateTimeOffset.FromUnixTimeSeconds((long)vehicle.Timestamp)
                    : timestamp))
            .GroupBy(vehicle => vehicle.VehicleId)
            .Select(reports => reports.MaxBy(report => report.Timestamp)!),
    ];

    /// <summary>A vehicle without GPS can be reported at 0, 0.</summary>
    private static bool IsOnEarth(Position position) =>
        position is { Latitude: >= -90 and <= 90 and not 0, Longitude: >= -180 and <= 180 and not 0 };
}
