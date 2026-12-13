using Commute.Core.Transit.Live;
using Commute.Infrastructure.Gtfs;
using Npgsql;

namespace Commute.Infrastructure.Realtime;

/// <summary>Remembers how late each route was.</summary>
public sealed class DelayHistoryStore(NpgsqlDataSource dataSource)
{
    /// <summary>Replaces what was stored for these routes and this period, for example by a worker that has restarted since.</summary>
    public async Task SaveAsync(DateTimeOffset periodStart, IReadOnlyCollection<RouteDelay> routes, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO realtime.delay_history (period_start, route_id, trips, average_delay_seconds, on_time)
            SELECT @start, * FROM unnest(@routes, @trips, @delays, @on_time)
            ON CONFLICT (period_start, route_id) DO UPDATE
            SET trips = excluded.trips, average_delay_seconds = excluded.average_delay_seconds, on_time = excluded.on_time
            """,
            ("start", periodStart.ToUniversalTime()),
            ("routes", routes.Select(route => route.RouteId).ToArray()),
            ("trips", routes.Select(route => route.Trips).ToArray()),
            ("delays", routes.Select(route => (int)route.AverageDelay.TotalSeconds).ToArray()),
            ("on_time", routes.Select(route => route.OnTime).ToArray()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RemoveBeforeAsync(DateTimeOffset oldest, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand(
            "DELETE FROM realtime.delay_history WHERE period_start < @oldest", ("oldest", oldest.ToUniversalTime()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
