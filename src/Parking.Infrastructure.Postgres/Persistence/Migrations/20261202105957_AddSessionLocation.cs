using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <summary>
    /// The park, zone and slot vehicle type fixed when a session opens (F4-D4, F4-D11). Sessions
    /// that already exist take the current configuration of their slot, the best record there is,
    /// and only then do the columns become required (no zero-id placeholders).
    /// </summary>
    public partial class AddSessionLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "park_id",
                schema: "core",
                table: "sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "vehicle_type",
                schema: "core",
                table: "sessions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "zone_id",
                schema: "core",
                table: "sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE core.sessions AS se
                SET park_id = s.park_id, zone_id = p.zone_id, vehicle_type = s.vehicle_type
                FROM core.slots AS s
                JOIN core.parks AS p ON p.id = s.park_id
                WHERE s.id = se.slot_id;
                """);

            migrationBuilder.Sql(
                """
                ALTER TABLE core.sessions
                    ALTER COLUMN park_id SET NOT NULL,
                    ALTER COLUMN vehicle_type SET NOT NULL,
                    ALTER COLUMN zone_id SET NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "park_id",
                schema: "core",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "vehicle_type",
                schema: "core",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "zone_id",
                schema: "core",
                table: "sessions");
        }
    }
}
