using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <summary>
    /// The occupancy aggregates (spec section 6.1; Q12, F4-D5) and the aggregation's progress, outside
    /// the EF model like the revenue tables, whose default privileges cover these. Hour rows are keyed
    /// by (hour, slot); the higher levels also by park, zone and vehicle type, because a slot may move
    /// within a day, week or month. Seconds keep millisecond precision. The occupancy rate is occupied
    /// over available seconds, computed when read, not stored.
    /// </summary>
    public partial class AddOccupancySummaries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE level text;
                BEGIN
                    FOREACH level IN ARRAY ARRAY['hour', 'day', 'week', 'month'] LOOP
                        EXECUTE format(
                            'CREATE TABLE analytics.%I (
                                period_start timestamptz NOT NULL,
                                slot_id uuid NOT NULL,
                                park_id uuid NOT NULL,
                                zone_id uuid NOT NULL,
                                vehicle_type character varying(16) NOT NULL,
                                occupied_seconds numeric(14,3) NOT NULL,
                                available_seconds numeric(14,3) NOT NULL,
                                transitions integer NOT NULL,
                                CONSTRAINT %I PRIMARY KEY (%s))',
                            'occupancy_' || level,
                            'pk_occupancy_' || level,
                            CASE WHEN level = 'hour' THEN 'period_start, slot_id'
                                 ELSE 'period_start, slot_id, park_id, zone_id, vehicle_type' END);
                    END LOOP;
                END;
                $$;

                -- The roll-ups read the periods of the slots they touched.
                CREATE INDEX ix_occupancy_hour_slot ON analytics.occupancy_hour (slot_id, period_start);
                CREATE INDEX ix_occupancy_day_slot ON analytics.occupancy_day (slot_id, period_start);

                CREATE TABLE analytics.aggregation_state (
                    id smallint NOT NULL
                        CONSTRAINT pk_aggregation_state PRIMARY KEY
                        CONSTRAINT ck_aggregation_state_single CHECK (id = 1),
                    aggregated_from timestamptz NOT NULL,
                    aggregated_until timestamptz NOT NULL,
                    received_watermark timestamptz NOT NULL,
                    archived_before timestamptz NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TABLE analytics.occupancy_hour, analytics.occupancy_day, analytics.occupancy_week,
                    analytics.occupancy_month, analytics.aggregation_state;
                """);
        }
    }
}
