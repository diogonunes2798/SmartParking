#!/usr/bin/env bash
# Runs once, on the primary's first start (after the image's 10_postgis.sh).
# parking_app is the login role of the API and workers; it does not own the database.
# Its privileges come from parking_app_rw, which the EF Core migration
# AddAuditAppendOnlyGuards grants (append-only audit, spec 6.1 / L2; decision F2-AUDIT).
# The migrations run as the owner (postgres), never as parking_app (decision F2-MIG).
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username postgres --dbname postgres \
  -v repl_password="${POSTGRES_REPLICATION_PASSWORD:?}" \
  -v app_password="${POSTGRES_APP_PASSWORD:?}" <<'EOSQL'
CREATE ROLE replicator WITH REPLICATION LOGIN PASSWORD :'repl_password';
SELECT pg_create_physical_replication_slot('replica_slot');
CREATE ROLE parking_app_rw NOLOGIN;
CREATE ROLE parking_app WITH LOGIN PASSWORD :'app_password';
GRANT parking_app_rw TO parking_app;
CREATE DATABASE parking TEMPLATE template_postgis;
EOSQL
