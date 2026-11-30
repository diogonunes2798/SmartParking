#!/usr/bin/env bash
# Runs once, on the primary's first start (after the image's 10_postgis.sh).
# parking_app is a plain LOGIN role with no grants and does not own the database:
# privileges (and the audit restrictions of spec 6.1 / L2) are set in F2.
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username postgres --dbname postgres \
  -v repl_password="${POSTGRES_REPLICATION_PASSWORD:?}" \
  -v app_password="${POSTGRES_APP_PASSWORD:?}" <<'EOSQL'
CREATE ROLE replicator WITH REPLICATION LOGIN PASSWORD :'repl_password';
SELECT pg_create_physical_replication_slot('replica_slot');
CREATE ROLE parking_app WITH LOGIN PASSWORD :'app_password';
CREATE DATABASE parking TEMPLATE template_postgis;
EOSQL
