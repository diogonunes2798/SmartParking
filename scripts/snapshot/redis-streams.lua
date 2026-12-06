-- What a stream and its consumer groups hold that survives a restart, one line per stream and group,
-- for the content digest of a snapshot (F5-H(6)). Idle and seen times follow the real clock and are
-- left out. Run by the default Redis user; KEYS is acceptable on a test environment only.
local function field(entry, name)
  for i = 1, #entry, 2 do
    if entry[i] == name then return entry[i + 1] end
  end
  return nil
end

local lines = {}
for _, key in ipairs(redis.call('KEYS', 'stream:*')) do
  if redis.call('TYPE', key).ok == 'stream' then
    local info = redis.call('XINFO', 'STREAM', key)
    local entries = {}
    for _, entry in ipairs(redis.call('XRANGE', key, '-', '+')) do
      entries[#entries + 1] = entry[1] .. ' ' .. table.concat(entry[2], ' ')
    end
    lines[#lines + 1] = key .. ' length=' .. redis.call('XLEN', key) .. ' last=' .. field(info, 'last-generated-id')
      .. ' entries=' .. redis.sha1hex(table.concat(entries, '\n'))
    for _, group in ipairs(redis.call('XINFO', 'GROUPS', key)) do
      lines[#lines + 1] = key .. ' group=' .. field(group, 'name') .. ' delivered=' .. field(group, 'last-delivered-id')
        .. ' pending=' .. field(group, 'pending')
    end
  end
end
table.sort(lines)
return lines
