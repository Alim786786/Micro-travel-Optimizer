using Commute.Infrastructure.Gtfs;
using Npgsql;

namespace Commute.Infrastructure.Realtime;

/// <summary>Keeps the last known position of each vehicle, and no history.</summary>
public sealed class VehicleStore(NpgsqlDataSource dataSource)
{
    public async Task SaveAsync(IReadOnlyCollection<VehicleSighting> vehicles, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO realtime.vehicle_positions_latest AS latest (vehicle_id, position, bearing, trip_id, route_id, timestamp)
            SELECT vehicle_id, ST_SetSRID(ST_MakePoint(lon, lat), 4326), bearing, trip_id, route_id, timestamp
            FROM unnest(@ids, @lons, @lats, @bearings, @trips, @routes, @timestamps)
                AS seen (vehicle_id, lon, lat, bearing, trip_id, route_id, timestamp)
            ON CONFLICT (vehicle_id) DO UPDATE
            SET position = excluded.position, bearing = excluded.bearing, trip_id = excluded.trip_id,
                route_id = excluded.route_id, timestamp = excluded.timestamp
            WHERE excluded.timestamp > latest.timestamp
            """,
            ("ids", vehicles.Select(vehicle => vehicle.VehicleId).ToArray()),
            ("lons", vehicles.Select(vehicle => vehicle.Lon).ToArray()),
            ("lats", vehicles.Select(vehicle => vehicle.Lat).ToArray()),
            ("bearings", vehicles.Select(vehicle => vehicle.Bearing).ToArray()),
            ("trips", vehicles.Select(vehicle => vehicle.TripId).ToArray()),
            ("routes", vehicles.Select(vehicle => vehicle.RouteId).ToArray()),
            ("timestamps", vehicles.Select(vehicle => vehicle.Timestamp.ToUniversalTime()).ToArray()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Removes the vehicles that haven't been seen since.</summary>
    public async Task RemoveBeforeAsync(DateTimeOffset oldest, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand(
            "DELETE FROM realtime.vehicle_positions_latest WHERE timestamp < @oldest", ("oldest", oldest.ToUniversalTime()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
