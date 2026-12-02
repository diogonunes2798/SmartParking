-- The availability state as a reader sees it, one sorted line per key, for scripts/fault-redis.ps1
-- (H1). A counter at zero and a counter never written are the same answer, so zeros are left out.
-- Run by the default Redis user; KEYS is acceptable on a test environment only.
local lines = {}
for _, pattern in ipairs({ 'slot:*', 'free:*', 'park:*', 'slots:park:*', 'parks:operator:*', 'geo:parks' }) do
  for _, key in ipairs(redis.call('KEYS', pattern)) do
    local kind = redis.call('TYPE', key).ok
    local parts = {}
    if kind == 'hash' then
      local entries = redis.call('HGETALL', key)
      for i = 1, #entries, 2 do
        if not (string.sub(key, 1, 5) == 'free:' and entries[i + 1] == '0') then
          parts[#parts + 1] = entries[i] .. '=' .. entries[i + 1]
        end
      end
    elseif kind == 'set' then
      parts = redis.call('SMEMBERS', key)
    else
      local entries = redis.call('ZRANGE', key, 0, -1, 'WITHSCORES')
      for i = 1, #entries, 2 do
        parts[#parts + 1] = entries[i] .. '=' .. entries[i + 1]
      end
    end
    table.sort(parts)
    if #parts > 0 then
      lines[#lines + 1] = key .. ' ' .. table.concat(parts, ';')
    end
  end
end
table.sort(lines)
return lines
