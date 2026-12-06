#!/usr/bin/env bash
# Logical digest of Redis, read from the primary by a client in its own container (F5-H(6)): the
# availability state as readers see it (dump-state.lua) and the streams with their groups. Prints
# "<name> <lines> <sha256>". Needs REDISCLI_AUTH (the default user).
set -euo pipefail

client=(redis-cli -h redis-primary -p 6379 --tls --cacert /tls/ca.crt -e)

for part in state:/scripts/dump-state.lua streams:/scripts/snapshot/redis-streams.lua; do
  name=${part%%:*}
  "${client[@]}" --eval "${part#*:}" > /tmp/out
  echo "$name $(wc -l < /tmp/out) $(sha256sum < /tmp/out | cut -d' ' -f1)"
done
