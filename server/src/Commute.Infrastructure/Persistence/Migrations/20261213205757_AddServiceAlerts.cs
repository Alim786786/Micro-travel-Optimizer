using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Commute.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "service_alerts",
                schema: "realtime",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    alerts = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_alerts", x => x.id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "service_alerts",
                schema: "realtime");
        }
    }
}
