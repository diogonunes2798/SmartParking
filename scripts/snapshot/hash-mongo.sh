#!/usr/bin/env bash
# Logical digest of the MongoDB database "parking", read from mongo1 (the primary) by clients in their
# own container (F5-H(6)): one line per collection, "<collection> <documents> <sha256 of its canonical
# Extended JSON export in _id order>". Needs MONGO_ROOT_PASSWORD, which never reaches a command line.
set -euo pipefail
: "${MONGO_ROOT_PASSWORD:?}"

shell=(mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt "mongodb://mongo1:27017/?directConnection=true")
auth='db.getSiblingDB("admin").auth("root", process.env.MONGO_ROOT_PASSWORD);'

# mongo1 takes the primary role back by priority; reads must come from it.
collections=$("${shell[@]}" --eval "
  for (let i = 0; i < 120 && !db.hello().isWritablePrimary; i++) { sleep(1000); }
  if (!db.hello().isWritablePrimary) { throw new Error('mongo1 is not primary'); }
  $auth
  const d = db.getSiblingDB('parking');
  d.getCollectionNames().filter(n => !n.startsWith('system.')).sort()
    .forEach(n => print(n + ' ' + d.getCollection(n).countDocuments({})));
")

umask 077
printf 'password: "%s"\n' "$MONGO_ROOT_PASSWORD" > /tmp/export.yaml

while read -r name documents; do
  [[ -n "$name" ]] || continue
  digest=$(mongoexport --config /tmp/export.yaml --quiet \
    --uri "mongodb://mongo1:27017/parking?directConnection=true&authSource=admin" \
    --username root --ssl --sslCAFile /etc/mongo/tls/ca.crt \
    --collection "$name" --jsonFormat=canonical --sort '{"_id":1}' </dev/null | sha256sum | cut -d' ' -f1)
  echo "$name $documents $digest"
done <<< "$collections"
