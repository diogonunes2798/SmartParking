#!/usr/bin/env bash
# Wrapper entrypoint for the MongoDB replica set members (compose H, step F1-9).
# Installs TLS material and the keyFile with the ownership and modes mongod
# demands (bind mounts from Windows look 0777), starts the one-time replica set
# initialisation in the background on the designated node, then hands over to
# the image's entrypoint.
set -euo pipefail

src=/tls-src
dst=/etc/mongo/tls

install -d -o mongodb -g mongodb -m 0700 "$dst"
install -o mongodb -g mongodb -m 0644 "$src/ca.crt" "$dst/ca.crt"
install -o mongodb -g mongodb -m 0400 "$src/mongo.pem" "$dst/mongo.pem"
install -o mongodb -g mongodb -m 0400 "$src/mongo-keyfile" "$dst/mongo-keyfile"

if [[ "${PARKING_MONGO_INIT:-false}" == "true" ]]; then
  gosu mongodb bash /opt/parking/init-replica-set.sh &
fi

exec docker-entrypoint.sh mongod --config /etc/mongo/conf/mongod.conf
