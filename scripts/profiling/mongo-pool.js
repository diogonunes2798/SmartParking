// The pool of session opens of a load run on V-MG (the same rows as the SQL of scripts/run-load.ps1): a driver, one of the
// driver's vehicles and a free active slot, in a fixed order, as tab-separated ids, one line each. Ids only, no personal data.
const target = db.getSiblingDB('parking');
const text = binary => binary.toUUID().toString().replace(/^UUID\("|"\)$/g, '');
const usedVehicles = new Set(target.sessions.find({ status: 'Open' }, { vehicleId: 1 }).toArray().map(s => text(s.vehicleId)));
const usedSlots = new Set(target.sessions.find({ status: 'Open' }, { slotId: 1 }).toArray().map(s => text(s.slotId)));
const vehicles = target.vehicles.find({}, { userId: 1 }).sort({ _id: 1 }).toArray().filter(v => !usedVehicles.has(text(v._id)));
const slots = target.slots.find({ isActive: true }, { _id: 1 }).sort({ _id: 1 }).toArray().filter(s => !usedSlots.has(text(s._id)));
const rows = Math.min(vehicles.length, slots.length);
for (let i = 0; i < rows; i++) {
  print('ROW\t' + text(vehicles[i].userId) + '\t' + text(vehicles[i]._id) + '\t' + text(slots[i]._id));
}
