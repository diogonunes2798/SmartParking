---
alwaysApply: true
description: Transactional outbox in PostgreSQL published to Redis Streams, behind interfaces.
---

# Messaging Rules

Replaces the kit's per-module outbox. Use the `messaging` skill for outbox and inbox concepts only. No messaging libraries.

## Domain events (outbox)

- **Commands write through `IOutbox`;** publishers send through `IEventBus`. Both interfaces live in `Application` and expose no Npgsql or Redis types.
- **Variant H:** `IOutbox` writes `messaging.outbox` in PostgreSQL, in the same transaction as the change and the audit entry. `IEventBus` publishes to `stream:domain` in Redis Streams.
- **V-PG and V-MG (decision Q1, provisional):** no bus, no projectors, no persisted outbox. The `IOutbox` implementation applies audit and revenue inside the command's transaction; `Application` interfaces stay the same.
- **Outbox reconciler (decision Q10):** republishes messages published more than N seconds ago that lack an inbox entry for some consumer in an explicit consumer set. The outbox is cleaned only after every consumer has recorded the message. Consult the advisor before implementing it.
- **Never publish directly from a command.**
- **The publisher reads with `FOR UPDATE SKIP LOCKED`** and sets `published_at` only after the stream accepts the message.
- **Consumers are idempotent** through `messaging.inbox`.

## Sensor events (not the outbox)

- **MongoDB first** (see `mongodb.md`), then `XADD` to `stream:occupancy` with `traceparent`. A Redis failure does not reject the event.
- **Consumer groups.** `XACK` only after the state is applied and `pending` is removed. Recover idle messages with `XAUTOCLAIM`.
- **Ordering and idempotency live in one Lua script:** state advances only with a newer `occurredAt` (tie: compare `eventId`); counters change only when the state changes.
- **A republisher** resends events with `pending: true` older than the configured age (default 30 s), in bounded batches.
- **Stream length limits** must not drop unprocessed messages under the tested load.
