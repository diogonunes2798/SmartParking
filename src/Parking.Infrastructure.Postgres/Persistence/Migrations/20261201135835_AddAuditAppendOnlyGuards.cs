using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parking.Infrastructure.Postgres.Persistence.Migrations
{
    /// <summary>
    /// Append-only audit (spec section 6.1, scenario L2) and the application's privileges.
    /// The trigger stops UPDATE, DELETE and TRUNCATE even for the owner; parking_app_rw (granted
    /// to the login role parking_app by deploy/postgres/initdb/20-roles.sh) gets only what the
    /// application needs, and on audit.entries only INSERT and SELECT. Roles are cluster-wide,
    /// so the role is created here only if the deployment has not created it already.
    /// </summary>
    public partial class AddAuditAppendOnlyGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE FUNCTION audit.reject_change() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'audit.entries is append-only: % is not allowed', TG_OP;
                END;
                $$;

                CREATE TRIGGER trg_entries_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON audit.entries
                    FOR EACH STATEMENT EXECUTE FUNCTION audit.reject_change();

                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'parking_app_rw') THEN
                        CREATE ROLE parking_app_rw NOLOGIN;
                    END IF;
                END;
                $$;

                REVOKE ALL ON ALL TABLES IN SCHEMA core, audit, messaging FROM PUBLIC;
                GRANT USAGE ON SCHEMA core, audit, messaging TO parking_app_rw;

                GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA core TO parking_app_rw;
                ALTER DEFAULT PRIVILEGES IN SCHEMA core GRANT SELECT, INSERT, UPDATE ON TABLES TO parking_app_rw;

                GRANT SELECT, INSERT ON audit.entries TO parking_app_rw;

                GRANT SELECT, INSERT, UPDATE, DELETE ON messaging.outbox TO parking_app_rw;
                GRANT SELECT, INSERT, DELETE ON messaging.inbox TO parking_app_rw;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The role is left in place: it is cluster-wide and also created by the deployment.
            migrationBuilder.Sql(
                """
                REVOKE ALL ON messaging.inbox, messaging.outbox, audit.entries FROM parking_app_rw;
                ALTER DEFAULT PRIVILEGES IN SCHEMA core REVOKE SELECT, INSERT, UPDATE ON TABLES FROM parking_app_rw;
                REVOKE ALL ON ALL TABLES IN SCHEMA core FROM parking_app_rw;
                REVOKE USAGE ON SCHEMA core, audit, messaging FROM parking_app_rw;

                DROP TRIGGER trg_entries_append_only ON audit.entries;
                DROP FUNCTION audit.reject_change();
                """);
        }
    }
}
