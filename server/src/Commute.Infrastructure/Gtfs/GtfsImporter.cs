using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Commute.Infrastructure.Gtfs;

/// <param name="Elapsed">Includes ANALYZE.</param>
public sealed record GtfsTableImport(string Table, long Rows, TimeSpan Elapsed);

/// <param name="AlreadyActive">This exact file was already the active feed, so nothing was changed.</param>
public sealed record GtfsImportResult(
    int FeedId,
    bool AlreadyActive,
    IReadOnlyList<GtfsTableImport> Tables,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Loads a GTFS zip next to the feed in use and swaps it in. Everything happens in one transaction, so readers
/// see the old feed until the new one is complete, and a failed import changes nothing.
/// </summary>
public sealed class GtfsImporter(NpgsqlDataSource dataSource, TimeProvider timeProvider, ILogger<GtfsImporter> logger)
{
    // Any constant works, as long as nothing else in this database uses it
    private const long ImportLockKey = 4_781_553_201;

    private static readonly string[] RequiredFiles = ["agency.txt", "routes.txt", "stops.txt", "trips.txt", "stop_times.txt"];

    // Every table with a feed_id
    private static readonly string[] FeedTables =
    [
        "agencies", "routes", "stops", "trips", "stop_times", "calendars", "calendar_dates", "shapes", "transfers", "footpaths",
    ];

    /// <param name="force">Import even when this exact file is already the active feed.</param>
    public async Task<GtfsImportResult> ImportAsync(GtfsFeedFile file, bool force, CancellationToken cancellationToken)
    {
        using var archive = new GtfsArchive(file.Path);
        CheckFiles(archive);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (!await connection.ScalarAsync<bool>(
            "SELECT pg_try_advisory_xact_lock(@key)", cancellationToken, ("key", ImportLockKey)))
        {
            throw new GtfsImportException("Another GTFS import is already running.");
        }

        var activeFeedId = await connection.ScalarAsync<int?>(
            "SELECT id FROM gtfs.feeds WHERE is_active AND sha256 = @sha256", cancellationToken, ("sha256", file.Sha256));
        if (activeFeedId is not null && !force)
        {
            return new GtfsImportResult(activeFeedId.Value, AlreadyActive: true, [], []);
        }

        var feedId = await InsertFeedAsync(connection, file, cancellationToken);
        var loader = new GtfsFeedLoader(connection, archive, feedId, logger);
        await loader.CopyFilesAsync(cancellationToken);
        await CheckReferencesAsync(connection, feedId, cancellationToken);
        await loader.BuildFootpathsAsync(cancellationToken);

        var warnings = await SetFeedDetailsAsync(connection, archive, feedId, cancellationToken);
        await SwapAsync(connection, feedId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new GtfsImportResult(feedId, AlreadyActive: false, loader.Tables, warnings);
    }

    private static void CheckFiles(GtfsArchive archive)
    {
        var missing = RequiredFiles.Where(name => !archive.Contains(name)).ToList();
        if (!archive.Contains("calendar.txt") && !archive.Contains("calendar_dates.txt"))
        {
            missing.Add("calendar.txt or calendar_dates.txt");
        }

        if (missing.Count > 0)
        {
            throw new GtfsImportException($"The zip is missing {string.Join(", ", missing)}.");
        }
    }

    // SetFeedDetailsAsync replaces the placeholder dates once the calendars are loaded
    private async Task<int> InsertFeedAsync(
        NpgsqlConnection connection,
        GtfsFeedFile file,
        CancellationToken cancellationToken) =>
        await connection.ScalarAsync<int>(
            """
            INSERT INTO gtfs.feeds (source, sha256, start_date, end_date, imported_at, is_active)
            VALUES (@source, @sha256, 'infinity', '-infinity', @now, false)
            RETURNING id
            """,
            cancellationToken,
            ("source", file.Source),
            ("sha256", file.Sha256),
            ("now", timeProvider.GetUtcNow()));

    /// <summary>Catches a truncated or inconsistent feed before it replaces a good one.</summary>
    private static async Task CheckReferencesAsync(
        NpgsqlConnection connection,
        int feedId,
        CancellationToken cancellationToken)
    {
        (string Problem, string Sql)[] checks =
        [
            ("trips.txt refers to unknown route", """
                SELECT t.route_id FROM gtfs.trips t
                LEFT JOIN gtfs.routes r ON r.feed_id = t.feed_id AND r.route_id = t.route_id
                WHERE t.feed_id = @feed AND r.route_id IS NULL LIMIT 1
                """),
            ("stop_times.txt refers to unknown trip", """
                SELECT s.trip_id FROM gtfs.stop_times s
                LEFT JOIN gtfs.trips t ON t.feed_id = s.feed_id AND t.trip_id = s.trip_id
                WHERE s.feed_id = @feed AND t.trip_id IS NULL LIMIT 1
                """),
            ("stop_times.txt refers to unknown stop", """
                SELECT s.stop_id FROM gtfs.stop_times s
                LEFT JOIN gtfs.stops p ON p.feed_id = s.feed_id AND p.stop_id = s.stop_id
                WHERE s.feed_id = @feed AND p.stop_id IS NULL LIMIT 1
                """),
        ];

        foreach (var (problem, sql) in checks)
        {
            if (await connection.ScalarAsync<string?>(sql, cancellationToken, ("feed", feedId)) is { } id)
            {
                throw new GtfsImportException($"{problem} '{id}'.");
            }
        }
    }

    private async Task<IReadOnlyList<string>> SetFeedDetailsAsync(
        NpgsqlConnection connection,
        GtfsArchive archive,
        int feedId,
        CancellationToken cancellationToken)
    {
        string? version = null;
        await foreach (var row in archive.ReadAsync("feed_info.txt", cancellationToken))
        {
            version ??= row.Text("feed_version");
        }

        await using var command = connection.CreateCommand(
            """
            UPDATE gtfs.feeds f
            SET version = @version, start_date = d.first, end_date = d.last
            FROM (
                SELECT min(first) AS first, max(last) AS last FROM (
                    SELECT start_date AS first, end_date AS last FROM gtfs.calendars WHERE feed_id = @feed
                    UNION ALL
                    SELECT date, date FROM gtfs.calendar_dates WHERE feed_id = @feed AND exception_type = 1
                ) dates
            ) d
            WHERE f.id = @feed AND d.first IS NOT NULL
            RETURNING f.start_date, f.end_date, (SELECT timezone FROM gtfs.agencies WHERE feed_id = @feed LIMIT 1)
            """,
            ("feed", feedId));
        command.Parameters.Add(new NpgsqlParameter("version", NpgsqlDbType.Text) { Value = (object?)version ?? DBNull.Value });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new GtfsImportException("The feed has no service dates.");
        }

        var (start, end) = (reader.GetFieldValue<DateOnly>(0), reader.GetFieldValue<DateOnly>(1));
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(reader.GetString(2));
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);

        return today < start || today > end
            ? [string.Create(CultureInfo.InvariantCulture, $"The feed has no service today: it covers {start:yyyy-MM-dd} to {end:yyyy-MM-dd}.")]
            : [];
    }

    private async Task SwapAsync(NpgsqlConnection connection, int feedId, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        long deleted = 0;
        foreach (var table in FeedTables)
        {
            deleted += await connection.ExecuteAsync(
                $"DELETE FROM gtfs.{table} WHERE feed_id <> @feed", cancellationToken, ("feed", feedId));
        }

        // Two statements, because Postgres checks the unique index on is_active row by row
        await connection.ExecuteAsync("UPDATE gtfs.feeds SET is_active = false WHERE is_active", cancellationToken);
        await connection.ExecuteAsync(
            "UPDATE gtfs.feeds SET is_active = true WHERE id = @feed", cancellationToken, ("feed", feedId));

        if (deleted > 0)
        {
            logger.LogInformation(
                "Deleted {Rows:N0} rows of the previous feed in {Seconds:F1} s", deleted, stopwatch.Elapsed.TotalSeconds);
        }
    }
}

/// <summary>Shorthand for the importer's SQL. No timeouts, because some statements go through millions of rows.</summary>
internal static class NpgsqlConnectionExtensions
{
    public static NpgsqlCommand CreateCommand(
        this NpgsqlConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 0 };
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    public static async Task<int> ExecuteAsync(
        this NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand(sql, parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<T?> ScalarAsync<T>(
        this NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand(sql, parameters);
        return await command.ExecuteScalarAsync(cancellationToken) is T value ? value : default;
    }
}
