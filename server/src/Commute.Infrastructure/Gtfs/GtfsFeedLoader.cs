using System.Diagnostics;
using Commute.Core;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using Npgsql;
using NpgsqlTypes;

namespace Commute.Infrastructure.Gtfs;

/// <summary>Copies the files of one feed into its tables, using binary COPY.</summary>
internal sealed class GtfsFeedLoader(NpgsqlConnection connection, GtfsArchive archive, int feedId, ILogger logger)
{
    private const double FootpathRadiusMeters = 400;

    private static readonly string[] Weekdays =
        ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"];

    private static readonly GeometryFactory Geometry = new(new PrecisionModel(), srid: 4326);

    private readonly List<GtfsTableImport> _tables = [];

    public IReadOnlyList<GtfsTableImport> Tables => _tables;

    public async Task CopyFilesAsync(CancellationToken cancellationToken)
    {
        await CopyAgenciesAsync(cancellationToken);
        await CopyRoutesAsync(cancellationToken);
        await CopyStopsAsync(cancellationToken);
        await CopyCalendarsAsync(cancellationToken);
        await CopyCalendarDatesAsync(cancellationToken);
        await CopyShapesAsync(cancellationToken);
        await CopyTripsAsync(cancellationToken);
        await CopyStopTimesAsync(cancellationToken);
        await CopyTransfersAsync(cancellationToken);
    }

    /// <summary>Stores every pair of stops close enough to walk between, once per direction.</summary>
    public async Task BuildFootpathsAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        // walk_seconds is Walking.EstimateSeconds in SQL
        var rows = await connection.ExecuteAsync(
            """
            INSERT INTO gtfs.footpaths (feed_id, from_stop_id, to_stop_id, distance_meters, walk_seconds)
            SELECT @feed, a.stop_id, b.stop_id, d.meters, ceil(d.meters * @detour / @speed)
            FROM gtfs.stops a
            JOIN gtfs.stops b
                ON ST_DWithin(a.location::geography, b.location::geography, @radius)
                AND b.feed_id = @feed AND b.location_type = 0 AND b.stop_id <> a.stop_id
            CROSS JOIN LATERAL (SELECT ST_Distance(a.location::geography, b.location::geography) AS meters) d
            WHERE a.feed_id = @feed AND a.location_type = 0
            """,
            cancellationToken,
            ("feed", feedId),
            ("radius", FootpathRadiusMeters),
            ("detour", Walking.DetourFactor),
            ("speed", Walking.SpeedMetersPerSecond));

        await FinishTableAsync("footpaths", rows, stopwatch, cancellationToken);
    }

    private Task CopyAgenciesAsync(CancellationToken cancellationToken) => CopyAsync(
        "agency.txt", "agencies", "agency_id, name, url, timezone", required: true,
        async (copy, row) =>
        {
            // agency_id is optional when there is only one agency
            await WriteAsync(copy, row.Text("agency_id") ?? "", cancellationToken);
            await WriteAsync(copy, row.RequiredText("agency_name"), cancellationToken);
            await WriteAsync(copy, row.Text("agency_url"), cancellationToken);
            await WriteAsync(copy, row.RequiredText("agency_timezone"), cancellationToken);
        },
        cancellationToken);

    private Task CopyRoutesAsync(CancellationToken cancellationToken) => CopyAsync(
        "routes.txt", "routes", "route_id, agency_id, short_name, long_name, type, color, text_color", required: true,
        async (copy, row) =>
        {
            await WriteAsync(copy, row.RequiredText("route_id"), cancellationToken);
            await WriteAsync(copy, row.Text("agency_id"), cancellationToken);
            await WriteAsync(copy, row.Text("route_short_name"), cancellationToken);
            await WriteAsync(copy, row.Text("route_long_name"), cancellationToken);
            await WriteAsync(copy, row.RequiredInteger("route_type"), cancellationToken);
            await WriteAsync(copy, row.Text("route_color"), cancellationToken);
            await WriteAsync(copy, row.Text("route_text_color"), cancellationToken);
        },
        cancellationToken);

    private Task CopyStopsAsync(CancellationToken cancellationToken) => CopyAsync(
        "stops.txt", "stops",
        "stop_id, code, name, location, location_type, parent_station_id, wheelchair_boarding", required: true,
        async (copy, row) =>
        {
            await WriteAsync(copy, row.RequiredText("stop_id"), cancellationToken);
            await WriteAsync(copy, row.Text("stop_code"), cancellationToken);
            await WriteAsync(copy, row.Text("stop_name"), cancellationToken);

            if (row.Number("stop_lat") is { } latitude && row.Number("stop_lon") is { } longitude)
            {
                var location = Geometry.CreatePoint(new Coordinate(longitude, latitude));
                await copy.WriteAsync(location, NpgsqlDbType.Geometry, cancellationToken);
            }
            else
            {
                await copy.WriteNullAsync(cancellationToken);
            }

            await WriteAsync(copy, row.Integer("location_type") ?? 0, cancellationToken);
            await WriteAsync(copy, row.Text("parent_station"), cancellationToken);
            await WriteAsync(copy, row.Integer("wheelchair_boarding") ?? 0, cancellationToken);
        },
        cancellationToken);

    private Task CopyCalendarsAsync(CancellationToken cancellationToken) => CopyAsync(
        "calendar.txt", "calendars", $"service_id, {string.Join(", ", Weekdays)}, start_date, end_date", required: false,
        async (copy, row) =>
        {
            await WriteAsync(copy, row.RequiredText("service_id"), cancellationToken);
            foreach (var day in Weekdays)
            {
                await copy.WriteAsync(row.RequiredInteger(day) == 1, NpgsqlDbType.Boolean, cancellationToken);
            }

            await copy.WriteAsync(row.RequiredDate("start_date"), NpgsqlDbType.Date, cancellationToken);
            await copy.WriteAsync(row.RequiredDate("end_date"), NpgsqlDbType.Date, cancellationToken);
        },
        cancellationToken);

    private Task CopyCalendarDatesAsync(CancellationToken cancellationToken) => CopyAsync(
        "calendar_dates.txt", "calendar_dates", "service_id, date, exception_type", required: false,
        async (copy, row) =>
        {
            await WriteAsync(copy, row.RequiredText("service_id"), cancellationToken);
            await copy.WriteAsync(row.RequiredDate("date"), NpgsqlDbType.Date, cancellationToken);
            await WriteAsync(copy, row.RequiredInteger("exception_type"), cancellationToken);
        },
        cancellationToken);

    /// <summary>
    /// Joins each shape's points into one line. GTFS doesn't promise that the points are in order, so they are
    /// all read into memory first.
    /// </summary>
    private async Task CopyShapesAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var shapes = new Dictionary<string, List<(int Sequence, Coordinate Position)>>();
        await foreach (var row in archive.ReadAsync("shapes.txt", cancellationToken))
        {
            var shapeId = row.RequiredText("shape_id");
            if (!shapes.TryGetValue(shapeId, out var points))
            {
                shapes.Add(shapeId, points = []);
            }

            points.Add((
                row.RequiredInteger("shape_pt_sequence"),
                new Coordinate(row.RequiredNumber("shape_pt_lon"), row.RequiredNumber("shape_pt_lat"))));
        }

        long rows = 0;
        await using (var copy = await BeginCopyAsync("shapes", "shape_id, path", cancellationToken))
        {
            // A line needs at least two points
            foreach (var (shapeId, points) in shapes.Where(shape => shape.Value.Count > 1))
            {
                var path = Geometry.CreateLineString([.. points.OrderBy(p => p.Sequence).Select(p => p.Position)]);

                await copy.StartRowAsync(cancellationToken);
                await WriteAsync(copy, feedId, cancellationToken);
                await WriteAsync(copy, shapeId, cancellationToken);
                await copy.WriteAsync(path, NpgsqlDbType.Geometry, cancellationToken);
                rows++;
            }

            await copy.CompleteAsync(cancellationToken);
        }

        await FinishTableAsync("shapes", rows, stopwatch, cancellationToken);
    }

    private Task CopyTripsAsync(CancellationToken cancellationToken) => CopyAsync(
        "trips.txt", "trips",
        "trip_id, route_id, service_id, headsign, direction_id, block_id, shape_id, wheelchair_accessible", required: true,
        async (copy, row) =>
        {
            await WriteAsync(copy, row.RequiredText("trip_id"), cancellationToken);
            await WriteAsync(copy, row.RequiredText("route_id"), cancellationToken);
            await WriteAsync(copy, row.RequiredText("service_id"), cancellationToken);
            await WriteAsync(copy, row.Text("trip_headsign"), cancellationToken);
            await WriteAsync(copy, row.Integer("direction_id"), cancellationToken);
            await WriteAsync(copy, row.Text("block_id"), cancellationToken);
            await WriteAsync(copy, row.Text("shape_id"), cancellationToken);
            await WriteAsync(copy, row.Integer("wheelchair_accessible") ?? 0, cancellationToken);
        },
        cancellationToken);

    private Task CopyStopTimesAsync(CancellationToken cancellationToken) => CopyAsync(
        "stop_times.txt", "stop_times",
        "trip_id, stop_sequence, stop_id, arrival_seconds, departure_seconds, pickup_type, drop_off_type", required: true,
        async (copy, row) =>
        {
            await WriteAsync(copy, row.RequiredText("trip_id"), cancellationToken);
            await WriteAsync(copy, row.RequiredInteger("stop_sequence"), cancellationToken);
            await WriteAsync(copy, row.RequiredText("stop_id"), cancellationToken);
            await WriteAsync(copy, row.Time("arrival_time"), cancellationToken);
            await WriteAsync(copy, row.Time("departure_time"), cancellationToken);
            await WriteAsync(copy, row.Integer("pickup_type") ?? 0, cancellationToken);
            await WriteAsync(copy, row.Integer("drop_off_type") ?? 0, cancellationToken);
        },
        cancellationToken);

    private Task CopyTransfersAsync(CancellationToken cancellationToken)
    {
        var id = 0;
        return CopyAsync(
            "transfers.txt", "transfers",
            """
            id, from_stop_id, to_stop_id, from_route_id, to_route_id, from_trip_id, to_trip_id,
            transfer_type, min_transfer_seconds
            """,
            required: false,
            async (copy, row) =>
            {
                await WriteAsync(copy, ++id, cancellationToken);
                await WriteAsync(copy, row.Text("from_stop_id"), cancellationToken);
                await WriteAsync(copy, row.Text("to_stop_id"), cancellationToken);
                await WriteAsync(copy, row.Text("from_route_id"), cancellationToken);
                await WriteAsync(copy, row.Text("to_route_id"), cancellationToken);
                await WriteAsync(copy, row.Text("from_trip_id"), cancellationToken);
                await WriteAsync(copy, row.Text("to_trip_id"), cancellationToken);
                await WriteAsync(copy, row.Integer("transfer_type") ?? 0, cancellationToken);
                await WriteAsync(copy, row.Integer("min_transfer_time"), cancellationToken);
            },
            cancellationToken);
    }

    /// <param name="writeRowAsync">Writes the values for <paramref name="columns"/>; feed_id is already written.</param>
    private async Task CopyAsync(
        string fileName,
        string table,
        string columns,
        bool required,
        Func<NpgsqlBinaryImporter, GtfsRow, Task> writeRowAsync,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        long rows = 0;
        await using (var copy = await BeginCopyAsync(table, columns, cancellationToken))
        {
            await foreach (var row in archive.ReadAsync(fileName, cancellationToken))
            {
                await copy.StartRowAsync(cancellationToken);
                await WriteAsync(copy, feedId, cancellationToken);
                await writeRowAsync(copy, row);
                rows++;
            }

            await copy.CompleteAsync(cancellationToken);
        }

        if (required && rows == 0)
        {
            throw new GtfsImportException($"{fileName} has no rows.");
        }

        await FinishTableAsync(table, rows, stopwatch, cancellationToken);
    }

    private async Task<NpgsqlBinaryImporter> BeginCopyAsync(string table, string columns, CancellationToken cancellationToken)
    {
        var copy = await connection.BeginBinaryImportAsync(
            $"COPY gtfs.{table} (feed_id, {columns}) FROM STDIN (FORMAT BINARY)", cancellationToken);
        copy.Timeout = TimeSpan.Zero;
        return copy;
    }

    private async Task FinishTableAsync(string table, long rows, Stopwatch stopwatch, CancellationToken cancellationToken)
    {
        // Without statistics for the new rows, the reference checks and the footpath query get poor plans
        await connection.ExecuteAsync($"ANALYZE gtfs.{table}", cancellationToken);

        _tables.Add(new GtfsTableImport(table, rows, stopwatch.Elapsed));
        logger.LogInformation("{Table}: {Rows:N0} rows in {Seconds:F1} s", table, rows, stopwatch.Elapsed.TotalSeconds);
    }

    private static Task WriteAsync(NpgsqlBinaryImporter copy, string? value, CancellationToken cancellationToken) =>
        value is null ? copy.WriteNullAsync(cancellationToken) : copy.WriteAsync(value, NpgsqlDbType.Text, cancellationToken);

    private static Task WriteAsync(NpgsqlBinaryImporter copy, int? value, CancellationToken cancellationToken) =>
        value is null ? copy.WriteNullAsync(cancellationToken) : copy.WriteAsync(value.Value, NpgsqlDbType.Integer, cancellationToken);
}
