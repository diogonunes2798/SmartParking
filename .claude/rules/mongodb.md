---
alwaysApply: true
description: MongoDB rules for indexes, idempotency, write concern and archiving.
---

# MongoDB Rules

The kit has no MongoDB guidance. Confirm driver APIs in the official documentation for the installed version.

## Indexes

- `occupancy_events`: `{parkId, occurredAt}`, `{slotId, occurredAt: -1}`, `{receivedAt}`, partial `{pending, receivedAt}` with filter `pending: true`, TTL on `expireAt`.
- **Indexes are created by an idempotent initialiser in code,** never by hand.
- **Every new query states the index it uses;** an integration test checks the plan for the hot queries.
- **V-MG:** `2dsphere` for park location; its indexes and settings are justified in `docs/baselines.md`.

## Idempotency

- **`_id` is the `eventId`.** Use a regular collection, not a time series collection.
- **A duplicate key means an already accepted event:** respond `200` with `status: duplicate` and do not publish.

## Write concern

- **Replica set of three nodes; `w: majority`, `j: true`;** reads from the primary.
- **Set both explicitly in configuration** and cover them with a test. V-MG multi-document transactions use the same write concern.
- **Never return `202` before the write is confirmed.**
- **Stored events are immutable.** Only `pending` and `expireAt` change.
- Invalid messages go to `rejected_events`.

## Archiving

- **Eligible:** older than 90 days by `TimeProvider`, already aggregated and not `pending`.
- **Order:** export to compressed NDJSON, verify count and hash, and only then set `expireAt`.
- **`expireAt` uses the real system clock,** because the TTL monitor ignores the simulated clock. Never set it on insert.
- **`Lifecycle:Enabled`** turns the policies on and off (scenario J1).
- **Archive format and storage accounting (decision Q4, provisional):** gzip-compressed NDJSON; storage counts one logical copy per repository (primary data and indexes plus archive files), with the physical total recorded separately.
