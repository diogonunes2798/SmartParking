#!/usr/bin/env bash
# One-time, idempotent replica set initialisation, run in the background on
# mongo1 by entrypoint.sh (decision F1-MONGO).
#
# With keyFile, authorisation is on from the first boot, so the root user is
# created through the localhost exception: this script talks to the local node
# over localhost. Steps: wait for all members, rs.initiate if not initialised,
# wait for PRIMARY, create root (localhost exception) and the app user, then
# write a marker that mongo1's healthcheck requires.
set -euo pipefail

marker=/data/db/.parking-init-complete
tls=(--tls --tlsCAFile /etc/mongo/tls/ca.crt)

log() { echo "[parking-init] $*"; }

: "${MONGO_ROOT_PASSWORD:?}" "${MONGO_APP_PASSWORD:?}"

# The application role (deploy/mongo/parking-roles.js, F3 step 12d). Idempotent, and also run on a volume
# that was initialised before the role existed, which is why it is not behind the marker.
apply_roles() {
  mongosh --quiet "${tls[@]}" --host localhost --authenticationDatabase admin --file /opt/parking/parking-roles.js
}

if [[ -f "$marker" ]]; then
  log "replica set already initialised; applying the application role once this node is primary"
  for _ in $(seq 1 120); do
    if mongosh --quiet "${tls[@]}" --host localhost --eval 'quit(db.hello().isWritablePrimary ? 0 : 1)' >/dev/null 2>&1; then
      apply_roles
      exit 0
    fi
    sleep 1
  done
  log "timed out waiting for the primary; the application role was not applied"
  exit 1
fi

wait_for() {
  local host=$1
  for _ in $(seq 1 120); do
    if mongosh --quiet "${tls[@]}" --host "$host" --eval 'db.hello().ok' >/dev/null 2>&1; then
      return 0
    fi
    sleep 1
  done
  log "timed out waiting for $host"
  exit 1
}

for host in localhost mongo2 mongo3; do
  wait_for "$host"
done
log "all members answer hello"

# Credentials reach mongosh through the environment, never the command line.
mongosh --quiet "${tls[@]}" --host localhost --eval '
// mongosh throws on command errors instead of returning ok: 0.
let initialised = true;
try { db.adminCommand({ replSetGetStatus: 1 }); }
catch (e) { if (e.code === 94) { initialised = false; } else { throw e; } }   // NotYetInitialized
if (!initialised) {
  const res = rs.initiate({
    _id: "rs0",
    writeConcernMajorityJournalDefault: true,
    members: [
      { _id: 0, host: "mongo1:27017", priority: 2 },
      { _id: 1, host: "mongo2:27017", priority: 1 },
      { _id: 2, host: "mongo3:27017", priority: 1 },
    ],
  });
  if (res.ok !== 1) { throw new Error("rs.initiate failed: " + JSON.stringify(res)); }
  print("[parking-init] rs.initiate done");
}

for (let i = 0; i < 120 && !db.hello().isWritablePrimary; i++) { sleep(1000); }
if (!db.hello().isWritablePrimary) { throw new Error("mongo1 did not become PRIMARY"); }

const admin = db.getSiblingDB("admin");
const env = process.env;
let authenticated = false;
try { authenticated = admin.auth("root", env.MONGO_ROOT_PASSWORD).ok === 1; } catch (e) { }
if (!authenticated) {
  // Localhost exception: allowed only while no user exists.
  admin.createUser({ user: "root", pwd: env.MONGO_ROOT_PASSWORD, roles: ["root"] },
                   { w: "majority", j: true });
  admin.auth("root", env.MONGO_ROOT_PASSWORD);
  print("[parking-init] root user created");
}

// Plain login with no roles yet, like parking_app in PostgreSQL; privileges are
// granted in F2 together with the collections and indexes.
if (admin.getUser("parking_app") === null) {
  admin.createUser({ user: "parking_app", pwd: env.MONGO_APP_PASSWORD, roles: [] },
                   { w: "majority", j: true });
  print("[parking-init] parking_app user created");
}
'

apply_roles

touch "$marker"
log "replica set ready"
