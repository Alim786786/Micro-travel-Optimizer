using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Commute.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRealtimeTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "realtime");

            migrationBuilder.CreateTable(
                name: "snapshots",
                schema: "realtime",
                columns: table => new
                {
                    feed = table.Column<string>(type: "text", nullable: false),
                    timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    gtfs_feed_id = table.Column<int>(type: "integer", nullable: false),
                    outcomes = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_snapshots", x => x.feed);
                });

            migrationBuilder.CreateTable(
                name: "trip_delays",
                schema: "realtime",
                columns: table => new
                {
                    feed = table.Column<string>(type: "text", nullable: false),
                    trip_id = table.Column<string>(type: "text", nullable: false),
                    service_date = table.Column<DateOnly>(type: "date", nullable: false),
                    delays = table.Column<int[]>(type: "integer[]", nullable: false),
                    is_live = table.Column<bool[]>(type: "boolean[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trip_delays", x => new { x.feed, x.trip_id, x.service_date });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "snapshots",
                schema: "realtime");

            migrationBuilder.DropTable(
                name: "trip_delays",
                schema: "realtime");
        }
    }
}
