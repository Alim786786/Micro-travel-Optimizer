using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Commute.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGeocodingLookups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "geocoding");

            migrationBuilder.CreateTable(
                name: "lookups",
                schema: "geocoding",
                columns: table => new
                {
                    query = table.Column<string>(type: "text", nullable: false),
                    places = table.Column<string>(type: "jsonb", nullable: false),
                    looked_up_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lookups", x => x.query);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lookups",
                schema: "geocoding");
        }
    }
}
