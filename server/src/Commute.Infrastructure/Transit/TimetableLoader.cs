using System.Data;
using System.Diagnostics;
using Commute.Core.Geocoding;
using Commute.Core.Transit;
using Commute.Infrastructure.Gtfs;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Commute.Infrastructure.Transit;

/// <summary>Everything kept in memory for one feed, so that it is swapped for the next one as a whole.</summary>
public sealed record LoadedTimetable(int FeedId, RaptorRouter Router, TransitPlaces Places);

/// <summary>Reads the active GTFS feed from the database into memory.</summary>
public sealed class TimetableLoader(NpgsqlDataSource dataSource, ILogger<TimetableLoader> logger)
{
    // calendars has one column per day, in this order
    private static readonly DayOfWeek[] Weekdays =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    ];

    /// <returns>Null when no feed has been imported.</returns>
    public async Task<int?> GetActiveFeedIdAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ScalarAsync<int?>("SELECT id FROM gtfs.feeds WHERE is_active", cancellationToken);
    }

    /// <returns>Null when no feed has been imported.</returns>
    public async Task<LoadedTimetable?> LoadAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        // Every query sees the same feed, even if an import replaces it and deletes its rows in the meantime
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        if (await CreateBuilderAsync(connection, cancellationToken) is not var (feedId, builder))
        {
            return null;
        }

        await AddStopsAsync(connection, feedId, builder, cancellationToken);
        await AddRoutesAsync(connection, feedId, builder, cancellationToken);
        await AddServicesAsync(connection, feedId, builder, cancellationToken);
        await AddTripsAsync(connection, feedId, builder, cancellationToken);
        await AddStopTimesAsync(connection, feedId, builder, cancellationToken);
        await AddFootpathsAsync(connection, feedId, builder, cancellationToken);
        var places = await ReadPlacesAsync(connection, feedId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var timetable = builder.Build();
        logger.LogInformation(
            "Loaded the timetable of feed {FeedId} in {Seconds:F1} s: {Trips:N0} trips in {Patterns:N0} patterns, {StopTimes:N0} stop times",
            feedId, stopwatch.Elapsed.TotalSeconds, timetable.TripCount, timetable.PatternCount, timetable.StopTimeCount);
        if (builder.SkippedTrips > 0)
        {
            logger.LogInformation(
                "Left out {Trips:N0} trips with fewer than two stops or without usable times", builder.SkippedTrips);
        }

        return new LoadedTimetable(feedId, new RaptorRouter(timetable), places);
    }

    private static async Task<(int FeedId, TimetableBuilder Builder)?> CreateBuilderAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        // GTFS requires every agency in a feed to have the same time zone
        await using var command = connection.CreateCommand(
            """
            SELECT f.id, f.start_date, f.end_date, (SELECT min(a.timezone) FROM gtfs.agencies a WHERE a.feed_id = f.id)
            FROM gtfs.feeds f WHERE f.is_active
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return (reader.GetInt32(0), new TimetableBuilder(
            TimeZoneInfo.FindSystemTimeZoneById(reader.GetString(3)),
            reader.GetFieldValue<DateOnly>(1),
            reader.GetFieldValue<DateOnly>(2)));
    }

    private static Task AddStopsAsync(
        NpgsqlConnection connection, int feedId, TimetableBuilder builder, CancellationToken cancellationToken) =>
        ReadAsync(
            connection,
            """
            SELECT stop_id, name, ST_Y(location), ST_X(location) FROM gtfs.stops
            WHERE feed_id = @feed AND location_type = 0 AND location IS NOT NULL ORDER BY stop_id
            """,
            feedId,
            row => builder.AddStop(row.GetString(0), GetText(row, 1), row.GetDouble(2), row.GetDouble(3)),
            cancellationToken);

    private static Task AddRoutesAsync(
        NpgsqlConnection connection, int feedId, TimetableBuilder builder, CancellationToken cancellationToken) =>
        ReadAsync(
            connection,
            "SELECT route_id, short_name, long_name, type, color, text_color FROM gtfs.routes WHERE feed_id = @feed",
            feedId,
            row => builder.AddRoute(new TransitRoute(
                row.GetString(0), GetText(row, 1), GetText(row, 2), row.GetInt32(3), GetText(row, 4), GetText(row, 5))),
            cancellationToken);

    private static async Task AddServicesAsync(
        NpgsqlConnection connection, int feedId, TimetableBuilder builder, CancellationToken cancellationToken)
    {
        await ReadAsync(
            connection,
            """
            SELECT service_id, start_date, end_date, monday, tuesday, wednesday, thursday, friday, saturday, sunday
            FROM gtfs.calendars WHERE feed_id = @feed
            """,
            feedId,
            row => builder.AddService(
                row.GetString(0),
                [.. Weekdays.Where((_, index) => row.GetBoolean(3 + index))],
                row.GetFieldValue<DateOnly>(1),
                row.GetFieldValue<DateOnly>(2)),
            cancellationToken);

        await ReadAsync(
            connection,
            "SELECT service_id, date, exception_type FROM gtfs.calendar_dates WHERE feed_id = @feed",
            feedId,
            row => builder.AddServiceException(row.GetString(0), row.GetFieldValue<DateOnly>(1), added: row.GetInt32(2) == 1),
            cancellationToken);
    }

    private static Task AddTripsAsync(
        NpgsqlConnection connection, int feedId, TimetableBuilder builder, CancellationToken cancellationToken) =>
        ReadAsync(
            connection,
            "SELECT trip_id, route_id, service_id, headsign FROM gtfs.trips WHERE feed_id = @feed",
            feedId,
            row => builder.AddTrip(row.GetString(0), row.GetString(1), row.GetString(2), GetText(row, 3)),
            cancellationToken);

    /// <summary>Millions of rows, so these are read with COPY, which is faster than a query.</summary>
    private static async Task AddStopTimesAsync(
        NpgsqlConnection connection, int feedId, TimetableBuilder builder, CancellationToken cancellationToken)
    {
        await using var copy = await connection.BeginBinaryExportAsync(
            $"""
            COPY (
                SELECT trip_id, stop_id, arrival_seconds, departure_seconds, pickup_type, drop_off_type
                FROM gtfs.stop_times WHERE feed_id = {feedId} ORDER BY trip_id, stop_sequence
            ) TO STDOUT (FORMAT BINARY)
            """,
            cancellationToken);
        copy.Timeout = TimeSpan.Zero;

        while (await copy.StartRowAsync(cancellationToken) != -1)
        {
            builder.AddStopTime(
                copy.Read<string>(NpgsqlDbType.Text),
                copy.Read<string>(NpgsqlDbType.Text),
                ReadSeconds(copy),
                ReadSeconds(copy),
                canBoard: copy.Read<int>(NpgsqlDbType.Integer) != 1,
                canAlight: copy.Read<int>(NpgsqlDbType.Integer) != 1);
        }
    }

    private static Task AddFootpathsAsync(
        NpgsqlConnection connection, int feedId, TimetableBuilder builder, CancellationToken cancellationToken) =>
        ReadAsync(
            connection,
            "SELECT from_stop_id, to_stop_id, walk_seconds FROM gtfs.footpaths WHERE feed_id = @feed",
            feedId,
            row => builder.AddFootpath(row.GetString(0), row.GetString(1), row.GetInt32(2)),
            cancellationToken);

    private static async Task<TransitPlaces> ReadPlacesAsync(
        NpgsqlConnection connection, int feedId, CancellationToken cancellationToken)
    {
        var (stations, stops) = (new List<KnownPlace>(), new List<KnownPlace>());
        await ReadAsync(
            connection,
            """
            SELECT name, ST_Y(location), ST_X(location), location_type FROM gtfs.stops
            WHERE feed_id = @feed AND location_type IN (0, 1) AND name IS NOT NULL AND location IS NOT NULL ORDER BY stop_id
            """,
            feedId,
            row => (row.GetInt32(3) == 1 ? stations : stops)
                .Add(new KnownPlace(row.GetString(0), new GeoPoint(row.GetDouble(1), row.GetDouble(2)))),
            cancellationToken);
        return new TransitPlaces(stations, stops);
    }

    private static async Task ReadAsync(
        NpgsqlConnection connection,
        string sql,
        int feedId,
        Action<NpgsqlDataReader> addRow,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand(sql, ("feed", feedId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            addRow(reader);
        }
    }

    private static string? GetText(NpgsqlDataReader row, int column) => row.IsDBNull(column) ? null : row.GetString(column);

    private static int? ReadSeconds(NpgsqlBinaryExporter copy)
    {
        if (!copy.IsNull)
        {
            return copy.Read<int>(NpgsqlDbType.Integer);
        }

        copy.Skip();
        return null;
    }
}
