using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonalData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "encrypted_plate",
                schema: "core",
                table: "vehicles",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "plate_index",
                schema: "core",
                table: "vehicles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "encrypted_email",
                schema: "core",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "encrypted_name",
                schema: "core",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_plate_index",
                schema: "core",
                table: "vehicles",
                column: "plate_index");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_vehicles_plate_index",
                schema: "core",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "encrypted_plate",
                schema: "core",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "plate_index",
                schema: "core",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "encrypted_email",
                schema: "core",
                table: "users");

            migrationBuilder.DropColumn(
                name: "encrypted_name",
                schema: "core",
                table: "users");
        }
    }
}
