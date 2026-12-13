using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Commute.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVehiclePositions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vehicle_positions_latest",
                schema: "realtime",
                columns: table => new
                {
                    vehicle_id = table.Column<string>(type: "text", nullable: false),
                    position = table.Column<Point>(type: "geometry(Point,4326)", nullable: false),
                    bearing = table.Column<float>(type: "real", nullable: true),
                    trip_id = table.Column<string>(type: "text", nullable: true),
                    route_id = table.Column<string>(type: "text", nullable: true),
                    timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vehicle_positions_latest", x => x.vehicle_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_vehicle_positions_latest_position",
                schema: "realtime",
                table: "vehicle_positions_latest",
                column: "position")
                .Annotation("Npgsql:IndexMethod", "gist");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vehicle_positions_latest",
                schema: "realtime");
        }
    }
}
