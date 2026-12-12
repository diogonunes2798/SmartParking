#!/usr/bin/env bash
# Logical digest of the PostgreSQL database "parking", read from the primary by a client in its own
# container (F5-H(6)): one line per table, "<schema.table> <rows> <sha256 of its COPY output>", rows
# ordered by primary key (by their text when a table has none). Session settings that change how a
# value is written are fixed. Needs PGPASSWORD.
set -euo pipefail

export PGSSLMODE=verify-full PGSSLROOTCERT=/tls/ca.crt PGCONNECT_TIMEOUT=10
export PGOPTIONS='-c timezone=UTC -c datestyle=ISO,MDY -c extra_float_digits=1 -c bytea_output=hex'
client=(psql -X -q -h postgres-primary -U postgres -d parking -v ON_ERROR_STOP=1 -At)

tables=$("${client[@]}" -F '|' -c "
  SELECT quote_ident(n.nspname) || '.' || quote_ident(c.relname),
         coalesce((SELECT string_agg(quote_ident(a.attname), ',' ORDER BY array_position(i.indkey::int2[], a.attnum))
                   FROM pg_index i
                   JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = ANY(i.indkey::int2[])
                   WHERE i.indrelid = c.oid AND i.indisprimary), '')
  FROM pg_class c
  JOIN pg_namespace n ON n.oid = c.relnamespace
  WHERE c.relkind = 'r' AND n.nspname IN ('core', 'audit', 'messaging', 'analytics', 'ingest', 'public')
    AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.objid = c.oid AND d.deptype = 'e')
  ORDER BY 1")
[[ -n "$tables" ]] || { echo "no tables found" >&2; exit 1; }

while IFS='|' read -r table key; do
  rows=$("${client[@]}" -c "SELECT count(*) FROM $table" </dev/null)
  digest=$("${client[@]}" -c "COPY (SELECT * FROM $table AS t ORDER BY ${key:-t::text}) TO STDOUT" </dev/null | sha256sum | cut -d' ' -f1)
  echo "$table $rows $digest"
done <<< "$tables"
