#!/usr/bin/env bash
# Runs last on the primary's first start. Enabling synchronous replication only
# now keeps the temporary init server from waiting for a standby that does not
# exist yet; the final server reads this file through include_if_exists.
set -euo pipefail

echo "synchronous_standby_names = 'FIRST 1 (replica)'" > "$PGDATA/sync_standby.conf"
