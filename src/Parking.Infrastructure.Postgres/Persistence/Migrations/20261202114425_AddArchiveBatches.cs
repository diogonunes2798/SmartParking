using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <summary>
    /// The manifests of the archive batches (F4-LIFE), outside the EF model. The default privileges of
    /// the analytics schema give the application SELECT, INSERT and UPDATE, never DELETE.
    /// </summary>
    public partial class AddArchiveBatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE TABLE analytics.archive_batches (
                    id uuid NOT NULL CONSTRAINT pk_archive_batches PRIMARY KEY,
                    state character varying(16) NOT NULL,
                    file_name text NOT NULL CONSTRAINT uq_archive_batches_file UNIQUE,
                    document_count integer NOT NULL,
                    sha256 character(64) NOT NULL,
                    boundary timestamptz NOT NULL,
                    created_at timestamptz NOT NULL,
                    updated_at timestamptz NOT NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE analytics.archive_batches;");
        }
    }
}
