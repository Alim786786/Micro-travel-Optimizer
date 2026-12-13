using System.Data;
using System.Text.Json;
using Commute.Core.Transit.Live;
using Commute.Infrastructure.Gtfs;
using Npgsql;
using NpgsqlTypes;

namespace Commute.Infrastructure.Realtime;

/// <summary>What the worker found in one version of a live feed.</summary>
/// <param name="Timestamp">When the TTC made it.</param>
/// <param name="GtfsFeedId">The import it was matched to.</param>
public sealed record SnapshotInfo(
    LiveFeed Feed, DateTimeOffset Timestamp, int GtfsFeedId, IReadOnlyDictionary<TripOutcome, int> Outcomes);

/// <summary>Hands the latest snapshot of each feed from the worker to the API.</summary>
public sealed class LiveSnapshotStore(NpgsqlDataSource dataSource)
{
    /// <summary>Replaces the feed's previous snapshot. Readers see either all of the old one or all of the new one.</summary>
    public async Task SaveAsync(SnapshotInfo snapshot, IReadOnlyCollection<TripDelay> trips, CancellationToken cancellationToken)
    {
        var feed = ToText(snapshot.Feed);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // First, because it locks the feed's row: two workers then wait for each other
        await using (var upsert = connection.CreateCommand(
            """
            INSERT INTO realtime.snapshots (feed, timestamp, gtfs_feed_id, outcomes) VALUES (@feed, @timestamp, @gtfs, @outcomes::jsonb)
            ON CONFLICT (feed) DO UPDATE
            SET timestamp = excluded.timestamp, gtfs_feed_id = excluded.gtfs_feed_id, outcomes = excluded.outcomes
            """,
            ("feed", feed),
            ("timestamp", snapshot.Timestamp.ToUniversalTime()),
            ("gtfs", snapshot.GtfsFeedId),
            ("outcomes", JsonSerializer.Serialize(snapshot.Outcomes))))
        {
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var delete = connection.CreateCommand("DELETE FROM realtime.trip_delays WHERE feed = @feed", ("feed", feed)))
        {
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var copy = await connection.BeginBinaryImportAsync(
            "COPY realtime.trip_delays (feed, trip_id, service_date, delays, is_live) FROM STDIN (FORMAT BINARY)", cancellationToken))
        {
            foreach (var trip in trips)
            {
                await copy.StartRowAsync(cancellationToken);
                await copy.WriteAsync(feed, NpgsqlDbType.Text, cancellationToken);
                await copy.WriteAsync(trip.TripId, NpgsqlDbType.Text, cancellationToken);
                await copy.WriteAsync(trip.ServiceDate, NpgsqlDbType.Date, cancellationToken);
                await copy.WriteAsync(trip.Delays, NpgsqlDbType.Array | NpgsqlDbType.Integer, cancellationToken);
                await copy.WriteAsync(trip.IsLive, NpgsqlDbType.Array | NpgsqlDbType.Boolean, cancellationToken);
            }

            await copy.CompleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <param name="isKnown">For snapshots that the caller already has, so that their trips aren't read again.</param>
    /// <returns>Every stored snapshot. Trips is null for the known ones.</returns>
    public async Task<List<(SnapshotInfo Info, List<TripDelay>? Trips)>> ReadAsync(
        Func<SnapshotInfo, bool> isKnown, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        // So that the trips belong to the snapshot, even if the worker replaces it in the meantime
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var snapshots = new List<SnapshotInfo>();
        await using (var command = connection.CreateCommand("SELECT feed, timestamp, gtfs_feed_id, outcomes::text FROM realtime.snapshots"))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                // Another version of the worker can know more feeds
                if (Enum.TryParse<LiveFeed>(reader.GetString(0), ignoreCase: true, out var feed))
                {
                    snapshots.Add(new SnapshotInfo(
                        feed,
                        reader.GetFieldValue<DateTimeOffset>(1),
                        reader.GetInt32(2),
                        JsonSerializer.Deserialize<Dictionary<TripOutcome, int>>(reader.GetString(3))!));
                }
            }
        }

        var result = new List<(SnapshotInfo, List<TripDelay>?)>();
        foreach (var snapshot in snapshots)
        {
            result.Add((snapshot, isKnown(snapshot) ? null : await ReadTripsAsync(connection, snapshot.Feed, cancellationToken)));
        }

        return result;
    }

    private static async Task<List<TripDelay>> ReadTripsAsync(NpgsqlConnection connection, LiveFeed feed, CancellationToken cancellationToken)
    {
        var trips = new List<TripDelay>();
        await using var command = connection.CreateCommand(
            "SELECT trip_id, service_date, delays, is_live FROM realtime.trip_delays WHERE feed = @feed", ("feed", ToText(feed)));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            trips.Add(new TripDelay(
                reader.GetString(0), reader.GetFieldValue<DateOnly>(1), reader.GetFieldValue<int[]>(2), reader.GetFieldValue<bool[]>(3)));
        }

        return trips;
    }

    private static string ToText(LiveFeed feed) => feed.ToString().ToLowerInvariant();
}
