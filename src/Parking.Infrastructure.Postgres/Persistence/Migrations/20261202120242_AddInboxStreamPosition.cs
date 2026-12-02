using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <summary>
    /// The stream position of each inbox row, which inbox retention compares with the oldest entry left
    /// in stream:domain (F4-LIFE). Rows written before have none and are never deleted. The application
    /// may update only this column.
    /// </summary>
    public partial class AddInboxStreamPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "stream_ms",
                schema: "messaging",
                table: "inbox",
                type: "bigint",
                nullable: true);
            migrationBuilder.Sql("GRANT UPDATE (stream_ms) ON messaging.inbox TO parking_app_rw;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "stream_ms",
                schema: "messaging",
                table: "inbox");
        }
    }
}
