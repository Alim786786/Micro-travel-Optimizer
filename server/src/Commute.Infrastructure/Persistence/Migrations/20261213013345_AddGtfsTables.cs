using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Commute.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGtfsTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "gtfs");

            migrationBuilder.CreateTable(
                name: "agencies",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    agency_id = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    url = table.Column<string>(type: "text", nullable: true),
                    timezone = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agencies", x => new { x.feed_id, x.agency_id });
                });

            migrationBuilder.CreateTable(
                name: "calendar_dates",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    service_id = table.Column<string>(type: "text", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    exception_type = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_calendar_dates", x => new { x.feed_id, x.service_id, x.date });
                });

            migrationBuilder.CreateTable(
                name: "calendars",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    service_id = table.Column<string>(type: "text", nullable: false),
                    monday = table.Column<bool>(type: "boolean", nullable: false),
                    tuesday = table.Column<bool>(type: "boolean", nullable: false),
                    wednesday = table.Column<bool>(type: "boolean", nullable: false),
                    thursday = table.Column<bool>(type: "boolean", nullable: false),
                    friday = table.Column<bool>(type: "boolean", nullable: false),
                    saturday = table.Column<bool>(type: "boolean", nullable: false),
                    sunday = table.Column<bool>(type: "boolean", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_calendars", x => new { x.feed_id, x.service_id });
                });

            migrationBuilder.CreateTable(
                name: "feeds",
                schema: "gtfs",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    source = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<string>(type: "text", nullable: true),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feeds", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "footpaths",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    from_stop_id = table.Column<string>(type: "text", nullable: false),
                    to_stop_id = table.Column<string>(type: "text", nullable: false),
                    distance_meters = table.Column<double>(type: "double precision", nullable: false),
                    walk_seconds = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_footpaths", x => new { x.feed_id, x.from_stop_id, x.to_stop_id });
                });

            migrationBuilder.CreateTable(
                name: "routes",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    route_id = table.Column<string>(type: "text", nullable: false),
                    agency_id = table.Column<string>(type: "text", nullable: true),
                    short_name = table.Column<string>(type: "text", nullable: true),
                    long_name = table.Column<string>(type: "text", nullable: true),
                    type = table.Column<int>(type: "integer", nullable: false),
                    color = table.Column<string>(type: "text", nullable: true),
                    text_color = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_routes", x => new { x.feed_id, x.route_id });
                });

            migrationBuilder.CreateTable(
                name: "shapes",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    shape_id = table.Column<string>(type: "text", nullable: false),
                    path = table.Column<LineString>(type: "geometry(LineString,4326)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shapes", x => new { x.feed_id, x.shape_id });
                });

            migrationBuilder.CreateTable(
                name: "stop_times",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    trip_id = table.Column<string>(type: "text", nullable: false),
                    stop_sequence = table.Column<int>(type: "integer", nullable: false),
                    stop_id = table.Column<string>(type: "text", nullable: false),
                    arrival_seconds = table.Column<int>(type: "integer", nullable: true),
                    departure_seconds = table.Column<int>(type: "integer", nullable: true),
                    pickup_type = table.Column<int>(type: "integer", nullable: false),
                    drop_off_type = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stop_times", x => new { x.feed_id, x.trip_id, x.stop_sequence });
                });

            migrationBuilder.CreateTable(
                name: "stops",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    stop_id = table.Column<string>(type: "text", nullable: false),
                    code = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    location = table.Column<Point>(type: "geometry(Point,4326)", nullable: true),
                    location_type = table.Column<int>(type: "integer", nullable: false),
                    parent_station_id = table.Column<string>(type: "text", nullable: true),
                    wheelchair_boarding = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stops", x => new { x.feed_id, x.stop_id });
                });

            migrationBuilder.CreateTable(
                name: "transfers",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    id = table.Column<int>(type: "integer", nullable: false),
                    from_stop_id = table.Column<string>(type: "text", nullable: true),
                    to_stop_id = table.Column<string>(type: "text", nullable: true),
                    from_route_id = table.Column<string>(type: "text", nullable: true),
                    to_route_id = table.Column<string>(type: "text", nullable: true),
                    from_trip_id = table.Column<string>(type: "text", nullable: true),
                    to_trip_id = table.Column<string>(type: "text", nullable: true),
                    transfer_type = table.Column<int>(type: "integer", nullable: false),
                    min_transfer_seconds = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transfers", x => new { x.feed_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "trips",
                schema: "gtfs",
                columns: table => new
                {
                    feed_id = table.Column<int>(type: "integer", nullable: false),
                    trip_id = table.Column<string>(type: "text", nullable: false),
                    route_id = table.Column<string>(type: "text", nullable: false),
                    service_id = table.Column<string>(type: "text", nullable: false),
                    headsign = table.Column<string>(type: "text", nullable: true),
                    direction_id = table.Column<int>(type: "integer", nullable: true),
                    block_id = table.Column<string>(type: "text", nullable: true),
                    shape_id = table.Column<string>(type: "text", nullable: true),
                    wheelchair_accessible = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trips", x => new { x.feed_id, x.trip_id });
                });

            migrationBuilder.CreateIndex(
                name: "IX_feeds_is_active",
                schema: "gtfs",
                table: "feeds",
                column: "is_active",
                unique: true,
                filter: "is_active");

            migrationBuilder.CreateIndex(
                name: "IX_stops_location",
                schema: "gtfs",
                table: "stops",
                column: "location")
                .Annotation("Npgsql:IndexMethod", "gist");

            // Distances in metres need the geography type. EF cannot create an index on an expression.
            migrationBuilder.Sql(
                """CREATE INDEX "IX_stops_location_geography" ON gtfs.stops USING gist ((location::geography));""");

            migrationBuilder.CreateIndex(
                name: "IX_trips_feed_id_route_id",
                schema: "gtfs",
                table: "trips",
                columns: new[] { "feed_id", "route_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agencies",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "calendar_dates",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "calendars",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "feeds",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "footpaths",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "routes",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "shapes",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "stop_times",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "stops",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "transfers",
                schema: "gtfs");

            migrationBuilder.DropTable(
                name: "trips",
                schema: "gtfs");
        }
    }
}
