#!/usr/bin/env bash
# Wrapper entrypoint for redis-primary and redis-replica (compose H, step F1-10).
# Installs the TLS material owned by redis with a private key at 0600, writes the
# effective configuration (shared redis.conf + password + replica link) so the
# secret never appears on the command line, then hands over to the image's
# entrypoint, which drops privileges to the redis user.
set -euo pipefail

role="${PARKING_REDIS_ROLE:?set PARKING_REDIS_ROLE to primary or replica}"
case "$role" in
  primary|replica) ;;
  *) echo "invalid PARKING_REDIS_ROLE: $role" >&2; exit 1 ;;
esac
: "${REDIS_PASSWORD:?}"

src=/tls-src
tls=/etc/redis/tls
run=/etc/redis/run

install -d -o redis -g redis -m 0700 "$tls" "$run"
install -o redis -g redis -m 0644 "$src/ca.crt" "$tls/ca.crt"
install -o redis -g redis -m 0644 "$src/redis.crt" "$tls/redis.crt"
install -o redis -g redis -m 0600 "$src/redis.key" "$tls/redis.key"

# ACL users (decision F3 step 12d): the single template, rendered here, inside the container.
: "${REDIS_API_PASSWORD:?}"
: "${REDIS_WORKERS_PASSWORD:?}"
for secret in "$REDIS_PASSWORD" "$REDIS_API_PASSWORD" "$REDIS_WORKERS_PASSWORD"; do
  [[ "$secret" =~ ^[A-Za-z0-9._~-]+$ ]] || { echo "Redis passwords may only use A-Z a-z 0-9 . _ ~ - (the ACL file is whitespace-separated)" >&2; exit 1; }
done
acl="$run/users.acl"
umask 077
rendered=$(<"/etc/redis/conf/users.acl.template")
rendered=${rendered//__REDIS_PASSWORD__/"$REDIS_PASSWORD"}
rendered=${rendered//__REDIS_API_PASSWORD__/"$REDIS_API_PASSWORD"}
rendered=${rendered//__REDIS_WORKERS_PASSWORD__/"$REDIS_WORKERS_PASSWORD"}
printf '%s\n' "$rendered" > "$acl"
chown redis:redis "$acl"

conf="$run/redis.conf"
umask 077
{
  echo "include /etc/redis/conf/redis.conf"
  echo "aclfile $acl"
  echo "masterauth \"$REDIS_PASSWORD\""
  if [[ "$role" == "replica" ]]; then
    echo "replicaof redis-primary 6379"
  fi
} > "$conf"
chown redis:redis "$conf"

exec docker-entrypoint.sh redis-server "$conf"
