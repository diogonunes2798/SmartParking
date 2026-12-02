using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <summary>
    /// The stored occupancy rate of Q12 (occupied / available seconds), generated from the two sums so
    /// the roll-ups never write it. A group's rate is <c>sum(occupied) / sum(available)</c>, never an
    /// average of these.
    /// </summary>
    public partial class AddOccupancyRate : Migration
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
                            'ALTER TABLE analytics.%I ADD COLUMN rate numeric GENERATED ALWAYS AS
                                (CASE WHEN available_seconds > 0 THEN occupied_seconds / available_seconds END) STORED',
                            'occupancy_' || level);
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
                ALTER TABLE analytics.occupancy_hour DROP COLUMN rate;
                ALTER TABLE analytics.occupancy_day DROP COLUMN rate;
                ALTER TABLE analytics.occupancy_week DROP COLUMN rate;
                ALTER TABLE analytics.occupancy_month DROP COLUMN rate;
                """);
        }
    }
}
