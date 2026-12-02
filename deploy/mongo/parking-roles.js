// The MongoDB role of the application (F3 step 12d). One source: init-replica-set.sh runs it in the
// compose, and the integration tests run the same file against a MongoDB of their own.
//
// Run with mongosh, authenticated as root: either with -u/-p on the command line (the tests), or with
// MONGO_ROOT_PASSWORD in the environment (the compose init script, which never puts a password on a command line).
// Idempotent: the role is created or updated, then granted to parking_app, so it also applies to a
// volume that was initialised before the role existed.
//
// The application reads and writes its two collections of the "parking" database and creates their
// indexes (the initialiser, spec 6.2). It cannot remove documents (events are immutable; the TTL
// monitor removes archived and rejected ones by itself), drop collections or databases, manage users,
// or touch another database.
const admin = db.getSiblingDB("admin");
if (process.env.MONGO_ROOT_PASSWORD) { admin.auth("root", process.env.MONGO_ROOT_PASSWORD); }
const role = "parkingData";
// No createCollection: insert and createIndex create a missing collection implicitly (MongoDB 9.0.8; checked by
// MongoRoleTests on a database that does not exist yet).
const actions = ["find", "insert", "update", "createIndex", "listIndexes"];
const privileges = ["occupancy_events", "rejected_events"].map(collection => ({
  resource: { db: "parking", collection },
  actions,
}));

if (admin.getRole(role) === null) {
  admin.createRole({ role, privileges, roles: [] }, { w: "majority", j: true });
  print(`[parking-roles] role ${role} created`);
} else {
  admin.updateRole(role, { privileges, roles: [] }, { w: "majority", j: true });
  print(`[parking-roles] role ${role} updated`);
}

if (admin.getUser("parking_app") !== null) {
  admin.grantRolesToUser("parking_app", [{ role, db: "admin" }], { w: "majority", j: true });
  print("[parking-roles] role granted to parking_app");
} else {
  print("[parking-roles] parking_app does not exist yet; the init script grants the role after creating it");
}
