// The MongoDB side of the integrity check of a measured run (F5-STEP10), run by scripts/integrity.ps1 on the
// primary, outside the measured window. INTEGRITY_ACTION=counts prints one JSON line with the counts (sessions
// are those of V-MG, the only variant that keeps them in MongoDB); =slot-state prints one line per slot of
// slot_state, "<slotId> <eventId> <state>", which V-MG writes with each event; =state prints one line per slot, "<slotId> <eventId> <type>", of its latest event: newest occurredAt and,
// on a tie, the greater eventId, which is the rule of occupancy.lua.
const target = db.getSiblingDB('parking');
const events = target.getCollection('occupancy_events');

if (process.env.INTEGRITY_ACTION === 'counts') {
  print(JSON.stringify({
    events: events.countDocuments({}),
    pending: events.countDocuments({ pending: true }),
    rejected: target.getCollection('rejected_events').countDocuments({}),
    sessions: target.getCollection('sessions').countDocuments({}),
  }));
} else if (process.env.INTEGRITY_ACTION === 'slot-state') {
  target.getCollection('slot_state').find().forEach((slot) => print(`${slot._id.toUUID()} ${slot.eventId.toUUID()} ${slot.state}`));
} else {
  events.aggregate(
    [
      { $sort: { slotId: 1, occurredAt: -1, _id: -1 } },
      { $group: { _id: '$slotId', eventId: { $first: '$_id' }, type: { $first: '$type' } } },
    ],
    { allowDiskUse: true },
  ).forEach((slot) => print(`${slot._id.toUUID()} ${slot.eventId.toUUID()} ${slot.type}`));
}
