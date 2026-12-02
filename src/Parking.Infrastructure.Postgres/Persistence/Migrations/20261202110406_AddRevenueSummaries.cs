using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <summary>
    /// The revenue aggregates (spec section 6.1; F4-D3, F4-AGG), outside the EF model: they are
    /// written and read with explicit SQL only. One row per period (UTC, Q13), slot, park, zone and
    /// vehicle type. The primary key starts with the period, which is what the reports filter by.
    /// The application may read, insert and update them, never delete.
    /// </summary>
    public partial class AddRevenueSummaries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE SCHEMA IF NOT EXISTS analytics;
                GRANT USAGE ON SCHEMA analytics TO parking_app_rw;
                ALTER DEFAULT PRIVILEGES IN SCHEMA analytics GRANT SELECT, INSERT, UPDATE ON TABLES TO parking_app_rw;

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
                                amount numeric(14,2) NOT NULL,
                                payments bigint NOT NULL,
                                CONSTRAINT %I PRIMARY KEY (period_start, slot_id, park_id, zone_id, vehicle_type))',
                            'revenue_' || level, 'pk_revenue_' || level);
                    END LOOP;
                END;
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TABLE analytics.revenue_hour, analytics.revenue_day, analytics.revenue_week, analytics.revenue_month;
                ALTER DEFAULT PRIVILEGES IN SCHEMA analytics REVOKE SELECT, INSERT, UPDATE ON TABLES FROM parking_app_rw;
                REVOKE USAGE ON SCHEMA analytics FROM parking_app_rw;
                DROP SCHEMA analytics;
                """);
        }
    }
}
