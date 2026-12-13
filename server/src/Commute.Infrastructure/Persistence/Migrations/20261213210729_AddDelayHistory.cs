using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Commute.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDelayHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "delay_history",
                schema: "realtime",
                columns: table => new
                {
                    period_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    route_id = table.Column<string>(type: "text", nullable: false),
                    trips = table.Column<int>(type: "integer", nullable: false),
                    average_delay_seconds = table.Column<int>(type: "integer", nullable: false),
                    on_time = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delay_history", x => new { x.period_start, x.route_id });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delay_history",
                schema: "realtime");
        }
    }
}
