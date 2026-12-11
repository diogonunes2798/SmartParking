-- The Redis side of the integrity check of a measured run (F5-STEP10), run by scripts/integrity.ps1 after
-- the measured window. One line per slot with events, "<slotId> <eventId> <state>", and one line starting
-- with "mismatch" per free:* counter that is not what the slot hashes add up to. KEYS is acceptable on a
-- test environment only.
local lines = {}
local due = {}

local function add(key, field)
  due[key] = due[key] or {}
  due[key][field] = (due[key][field] or 0) + 1
end

for _, index in ipairs(redis.call('KEYS', 'slots:park:*')) do
  for _, slotId in ipairs(redis.call('SMEMBERS', index)) do
    local h = redis.call('HMGET', 'slot:' .. slotId, 'state', 'eventId', 'parkId', 'vehicleType', 'active')
    local state, eventId, parkId, vehicleType, active = h[1], h[2], h[3], h[4], h[5]
    if eventId then
      lines[#lines + 1] = slotId .. ' ' .. eventId .. ' ' .. state
    end
    if parkId and active == '1' and (not state or state == 'free') then
      add('free:park:' .. parkId, vehicleType)
      local zoneId = redis.call('HGET', 'park:' .. parkId, 'zoneId')
      if zoneId then
        add('free:zone:' .. zoneId, vehicleType)
      end
    end
  end
end

for _, key in ipairs(redis.call('KEYS', 'free:*')) do
  local entries = redis.call('HGETALL', key)
  due[key] = due[key] or {}
  for i = 1, #entries, 2 do
    due[key][entries[i]] = (due[key][entries[i]] or 0) - tonumber(entries[i + 1])
  end
end

for key, fields in pairs(due) do
  for field, difference in pairs(fields) do
    if difference ~= 0 then
      lines[#lines + 1] = 'mismatch ' .. key .. ' ' .. field .. ' ' .. difference
    end
  end
end

table.sort(lines)
return lines
