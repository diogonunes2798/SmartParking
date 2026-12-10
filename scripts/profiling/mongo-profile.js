// The MongoDB profiler of a measured run (F5-PROFILE), run by scripts/profiling.ps1 on the primary.
// PROFILE_ACTION=start empties and sizes system.profile and turns level 1 on; anything else turns it off
// and prints one JSON line with the slow operations grouped by shape. Only summary fields leave the
// database: never command or originatingCommand, which carry the values of the queries.
const target = db.getSiblingDB('parking');
const slowms = 100;
const sizeMb = 32;

target.setProfilingLevel(0);
if (process.env.PROFILE_ACTION === 'start') {
  target.system.profile.drop();
  // The default of 1 MB would roll over during a load run.
  target.createCollection('system.profile', { capped: true, size: sizeMb * 1024 * 1024 });
  target.setProfilingLevel(1, { slowms: slowms });
  print(JSON.stringify({ started: true }));
} else {
  const shapes = target.system.profile.aggregate([
    {
      $group: {
        _id: { op: '$op', ns: '$ns', plan: '$planSummary' },
        count: { $sum: 1 },
        totalMillis: { $sum: '$millis' },
        maxMillis: { $max: '$millis' },
        keysExamined: { $sum: '$keysExamined' },
        docsExamined: { $sum: '$docsExamined' },
      },
    },
    { $sort: { totalMillis: -1 } },
    { $limit: 50 },
  ]).toArray();
  print(JSON.stringify({
    slowms: slowms,
    sizeMb: sizeMb,
    shapes: shapes.map(s => ({
      op: s._id.op, ns: s._id.ns, plan: s._id.plan || null, count: Number(s.count), totalMillis: Number(s.totalMillis),
      maxMillis: Number(s.maxMillis), keysExamined: Number(s.keysExamined), docsExamined: Number(s.docsExamined),
    })),
  }));
}
