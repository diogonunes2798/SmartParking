#!/usr/bin/env bash
# Wraps the official entrypoint of the PostGIS image.
#  1. Copies the TLS material from the read-only bind mount with the owner and
#     permissions PostgreSQL requires (Windows bind mounts show 0777).
#  2. On the replica, bootstraps PGDATA from the primary with pg_basebackup the
#     first time, or after an interrupted bootstrap.
#  3. Hands over to docker-entrypoint.sh with the role's configuration file.
set -euo pipefail

role="${PARKING_PG_ROLE:?PARKING_PG_ROLE must be primary or replica}"
case "$role" in
  primary | replica) ;;
  *) echo "Unknown PARKING_PG_ROLE: $role" >&2; exit 1 ;;
esac

tls_dir=/etc/postgresql/tls
install -d -m 0755 "$tls_dir"
install -m 0644 -o postgres -g postgres /tls-src/ca.crt "$tls_dir/ca.crt"
install -m 0644 -o postgres -g postgres /tls-src/postgres.crt "$tls_dir/server.crt"
install -m 0600 -o postgres -g postgres /tls-src/postgres.key "$tls_dir/server.key"

# Written only after pg_basebackup succeeds; PG_VERSION alone can survive an
# interrupted copy.
bootstrap_marker="$PGDATA/.parking-bootstrap-complete"

if [ "$role" = replica ] && [ ! -f "$bootstrap_marker" ]; then
  echo "replica: waiting for postgres-primary to accept TCP connections"
  until gosu postgres pg_isready --host=postgres-primary --port=5432 --quiet; do
    sleep 2
  done

  echo "replica: bootstrapping PGDATA with pg_basebackup"
  rm -rf "$PGDATA"
  install -d -m 0700 -o postgres -g postgres "$PGDATA"

  if ! PGPASSWORD="${POSTGRES_REPLICATION_PASSWORD:?}" gosu postgres pg_basebackup \
      --dbname="host=postgres-primary port=5432 user=replicator sslmode=verify-full sslrootcert=$tls_dir/ca.crt" \
      --pgdata="$PGDATA" \
      --wal-method=stream \
      --write-recovery-conf \
      --slot=replica_slot \
      --checkpoint=fast; then
    echo "replica: pg_basebackup failed; clearing PGDATA" >&2
    rm -rf "$PGDATA"
    exit 1
  fi

  gosu postgres touch "$bootstrap_marker"
fi

exec docker-entrypoint.sh postgres -c config_file="/etc/postgresql/conf/postgresql.$role.conf"
