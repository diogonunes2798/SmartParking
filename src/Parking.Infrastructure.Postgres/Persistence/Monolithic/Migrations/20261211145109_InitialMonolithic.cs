using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic.Migrations
{
    /// <inheritdoc />
    public partial class InitialMonolithic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ingest");

            migrationBuilder.CreateTable(
                name: "occupancy_events",
                schema: "ingest",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sensor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    park_id = table.Column<Guid>(type: "uuid", nullable: false),
                    zone_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sensor_type = table.Column<string>(type: "text", nullable: true),
                    metadata = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_occupancy_events", x => x.event_id);
                    table.CheckConstraint("ck_occupancy_events_type", "type IN ('free', 'occupied')");
                });

            migrationBuilder.CreateTable(
                name: "rejected_events",
                schema: "ingest",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    errors = table.Column<string>(type: "jsonb", nullable: false),
                    body = table.Column<byte[]>(type: "bytea", nullable: false),
                    body_length = table.Column<long>(type: "bigint", nullable: false),
                    truncated = table.Column<bool>(type: "boolean", nullable: false),
                    expire_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rejected_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "slot_state",
                schema: "ingest",
                columns: table => new
                {
                    slot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_slot_state", x => x.slot_id);
                    table.CheckConstraint("ck_slot_state_state", "state IN ('free', 'occupied')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_occupancy_events_park_occurred",
                schema: "ingest",
                table: "occupancy_events",
                columns: new[] { "park_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_occupancy_events_received",
                schema: "ingest",
                table: "occupancy_events",
                column: "received_at");

            migrationBuilder.CreateIndex(
                name: "ix_occupancy_events_slot_occurred",
                schema: "ingest",
                table: "occupancy_events",
                columns: new[] { "slot_id", "occurred_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_rejected_events_expire",
                schema: "ingest",
                table: "rejected_events",
                column: "expire_at");

            // The application role, as in the shared migrations (parking_app_rw). Stored events are immutable: no UPDATE.
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA ingest FROM PUBLIC;
                GRANT USAGE ON SCHEMA ingest TO parking_app_rw;
                GRANT SELECT, INSERT, DELETE ON ingest.occupancy_events, ingest.rejected_events TO parking_app_rw;
                GRANT SELECT, INSERT, UPDATE ON ingest.slot_state TO parking_app_rw;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "occupancy_events",
                schema: "ingest");

            migrationBuilder.DropTable(
                name: "rejected_events",
                schema: "ingest");

            migrationBuilder.DropTable(
                name: "slot_state",
                schema: "ingest");
        }
    }
}
