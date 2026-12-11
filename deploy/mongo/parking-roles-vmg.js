// The MongoDB role of the application in variant V-MG (F6 step 5). The compose mounts this file in place of
// parking-roles.js, so the init script and the integration tests run it the same way (see there for the usage).
//
// Same rules as variant H (read, write, create indexes; never remove a document, drop, manage users or touch
// another database), over the collections of V-MG, and one more: the audit log is append-only. The role may
// insert and read audit entries but not update them, as the relational variants' role may not (AuditAppendOnlyTests).
const admin = db.getSiblingDB("admin");
if (process.env.MONGO_ROOT_PASSWORD) { admin.auth("root", process.env.MONGO_ROOT_PASSWORD); }
const role = "parkingData";
const levels = ["hour", "day", "week", "month"];
const readWrite = [
  "occupancy_events", "rejected_events", "slot_state", "aggregation_state", "archive_batches",
  "parks", "slots", "sensors", "tariffs", "tariff_guards", "sessions", "payments", "users", "vehicles", "payment_methods",
  ...levels.map(level => `occupancy_${level}`), ...levels.map(level => `revenue_${level}`),
];
const actions = ["find", "insert", "update", "createIndex", "listIndexes"];
const privileges = [
  ...readWrite.map(collection => ({ resource: { db: "parking", collection }, actions })),
  { resource: { db: "parking", collection: "audit_entries" }, actions: ["find", "insert", "createIndex", "listIndexes"] },
];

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
