-- Occupancy state and availability counters in Redis (spec sections 6.3 and 7.1 step 5, Q14;
-- decisions F3-PLAN, F3-D6 and F3-LUA). One script, three operations, run atomically by Redis:
--
--   event slotId eventId type occurredAtMs
--     -> changed | applied | stale | duplicate
--   slot  slotId version parkId vehicleType active(1|0)
--     -> applied | stale
--   park  parkId version zoneId operatorId name capacity type latitude longitude
--     -> applied | stale
--
-- Every operation ends in reconcile(slot): the slot hash records in cPark/cZone/cType exactly what
-- it adds to the free:* counters; reconcile removes that and adds what is due now (configured,
-- active and free; a slot without events is free, spec 7.3; the zone is the park's current zone).
-- The result therefore does not depend on the order of operations.
--
-- Keys are derived from hash values, not passed in KEYS: supported on a standalone Redis only,
-- which is what spec 6.3 deploys (F3-LUA, decision 3a).

local op = ARGV[1]

-- Byte-wise a < b, independent of the server's locale (Lua's '<' on strings uses strcoll).
local function bytes_less(a, b)
  local n = math.min(#a, #b)
  for i = 1, n do
    local x, y = string.byte(a, i), string.byte(b, i)
    if x ~= y then
      return x < y
    end
  end
  return #a < #b
end

local function changed(parkId)
  if parkId then
    redis.call('PUBLISH', 'occupancy.changed', parkId)
  end
end

local function reconcile(slotId)
  local key = 'slot:' .. slotId
  local h = redis.call('HMGET', key, 'state', 'parkId', 'vehicleType', 'active', 'cPark', 'cZone', 'cType')
  local state, parkId, vehicleType, active, cPark, cZone, cType = h[1], h[2], h[3], h[4], h[5], h[6], h[7]

  local dPark, dZone, dType = false, false, false
  if parkId and active == '1' and (not state or state == 'free') then
    dPark, dType = parkId, vehicleType
    dZone = redis.call('HGET', 'park:' .. parkId, 'zoneId')
  end

  if cPark == dPark and cZone == dZone and cType == dType then
    return
  end

  if cPark then redis.call('HINCRBY', 'free:park:' .. cPark, cType, -1) end
  if cZone then redis.call('HINCRBY', 'free:zone:' .. cZone, cType, -1) end
  if dPark then redis.call('HINCRBY', 'free:park:' .. dPark, dType, 1) end
  if dZone then redis.call('HINCRBY', 'free:zone:' .. dZone, dType, 1) end

  if dPark then
    redis.call('HSET', key, 'cPark', dPark, 'cType', dType)
  else
    redis.call('HDEL', key, 'cPark', 'cType')
  end
  if dZone then
    redis.call('HSET', key, 'cZone', dZone)
  else
    redis.call('HDEL', key, 'cZone')
  end

  changed(cPark)
  if dPark ~= cPark then
    changed(dPark)
  end
end

if op == 'event' then
  local slotId, eventId, eventType, occurredAt = ARGV[2], ARGV[3], ARGV[4], tonumber(ARGV[5])
  if (eventType ~= 'free' and eventType ~= 'occupied') or not occurredAt then
    return redis.error_reply('ERR invalid occupancy event')
  end

  local key = 'slot:' .. slotId
  local current = redis.call('HMGET', key, 'occurredAt', 'eventId', 'state')
  if current[1] then
    local currentAt = tonumber(current[1])
    if occurredAt < currentAt then
      return 'stale'
    end
    if occurredAt == currentAt then
      if eventId == current[2] then
        return 'duplicate'
      end
      if bytes_less(eventId, current[2]) then
        return 'stale'
      end
    end
  end

  local previous = current[3] or 'free'
  redis.call('HSET', key, 'state', eventType, 'occurredAt', ARGV[5], 'eventId', eventId)
  reconcile(slotId)
  if previous ~= eventType then
    return 'changed'
  end
  return 'applied'
end

if op == 'slot' then
  local slotId, version, parkId = ARGV[2], tonumber(ARGV[3]), ARGV[4]
  local key = 'slot:' .. slotId
  local current = redis.call('HMGET', key, 'configVersion', 'parkId')
  if current[1] and version <= tonumber(current[1]) then
    return 'stale'
  end

  if current[2] and current[2] ~= parkId then
    redis.call('SREM', 'slots:park:' .. current[2], slotId)
  end
  redis.call('SADD', 'slots:park:' .. parkId, slotId)
  redis.call('HSET', key, 'configVersion', ARGV[3], 'parkId', parkId, 'vehicleType', ARGV[5], 'active', ARGV[6])
  reconcile(slotId)
  return 'applied'
end

if op == 'park' then
  local parkId, version, zoneId, operatorId = ARGV[2], tonumber(ARGV[3]), ARGV[4], ARGV[5]
  local key = 'park:' .. parkId
  local current = redis.call('HMGET', key, 'version', 'zoneId', 'operatorId')
  if current[1] and version <= tonumber(current[1]) then
    return 'stale'
  end

  if current[3] and current[3] ~= operatorId then
    redis.call('SREM', 'parks:operator:' .. current[3], parkId)
  end
  redis.call('SADD', 'parks:operator:' .. operatorId, parkId)
  redis.call('HSET', key, 'version', ARGV[3], 'zoneId', zoneId, 'operatorId', operatorId,
    'name', ARGV[6], 'capacity', ARGV[7], 'type', ARGV[8], 'latitude', ARGV[9], 'longitude', ARGV[10])
  redis.call('GEOADD', 'geo:parks', ARGV[10], ARGV[9], parkId)

  if current[2] ~= zoneId then
    for _, slotId in ipairs(redis.call('SMEMBERS', 'slots:park:' .. parkId)) do
      reconcile(slotId)
    end
  end
  return 'applied'
end

return redis.error_reply('ERR unknown occupancy operation')
