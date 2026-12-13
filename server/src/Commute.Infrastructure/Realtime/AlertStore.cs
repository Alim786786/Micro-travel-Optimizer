using System.Text.Json;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Gtfs;
using Npgsql;

namespace Commute.Infrastructure.Realtime;

/// <param name="Timestamp">When the TTC made the list.</param>
public sealed record AlertSnapshot(DateTimeOffset Timestamp, IReadOnlyList<ServiceAlert> Alerts);

/// <summary>Hands the current service alerts from the worker to the API, as one JSON document.</summary>
public sealed class AlertStore(NpgsqlDataSource dataSource)
{
    public async Task SaveAsync(AlertSnapshot snapshot, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand(
            """
            INSERT INTO realtime.service_alerts (id, timestamp, alerts) VALUES (1, @timestamp, @alerts::jsonb)
            ON CONFLICT (id) DO UPDATE SET timestamp = excluded.timestamp, alerts = excluded.alerts
            """,
            ("timestamp", snapshot.Timestamp.ToUniversalTime()),
            ("alerts", JsonSerializer.Serialize(snapshot.Alerts)));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <param name="known">The timestamp of the alerts that the caller already has.</param>
    /// <returns>Null when there is nothing else than those.</returns>
    public async Task<AlertSnapshot?> ReadAsync(DateTimeOffset? known, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand(
            "SELECT timestamp, alerts::text FROM realtime.service_alerts WHERE timestamp <> @known",
            ("known", (known ?? DateTimeOffset.UnixEpoch).ToUniversalTime()));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AlertSnapshot(
                reader.GetFieldValue<DateTimeOffset>(0), JsonSerializer.Deserialize<IReadOnlyList<ServiceAlert>>(reader.GetString(1))!)
            : null;
    }
}
