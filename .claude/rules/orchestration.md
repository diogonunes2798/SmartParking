---
alwaysApply: true
description: docker compose with CPU and memory quotas (report section 7.1.2); no Aspire.
---

# Orchestration Rules

Replaces Aspire. Do not use the `aspire` skill.

- **One compose file per variant** in `deploy/`: `compose.h.yml`, `compose.vpg.yml`, `compose.vmg.yml`.
- **Every container declares CPU and memory limits** and a healthcheck.
- **Budget per variant:** 6 vCPU and 12 GB. API: 2 vCPU and 2 GB. Load generator: 2 vCPU and 2 GB. Docker VM: 18 GB.
- **Initial split for H (decision Q9a):** PostgreSQL 1.5 vCPU / 3 GB; MongoDB 2.25 / 5.5; Redis 0.5 / 1.5; workers 1.75 vCPU / 2 GB in total.
- **One container per `Parking.Workers` instance.** Instance 1 (1.0 vCPU) runs the publisher, one projector, the republisher, the outbox reconciler, aggregation and lifecycle. Instances 2 to 4 (0.25 vCPU each) run projectors only.
- **V-PG and V-MG (decision Q9b):** the API keeps 2 vCPU / 2 GB; the variant's 6 vCPU / 12 GB go to the database and the aggregation and lifecycle workers.
- **All workers count against the variant budget.** Primaries and replicas share their engine's budget; the final split is fixed in the formative run (spec question Q9).
- **Exact image tags,** recorded in `docs/versions.md`.
- **No limit or setting changes after tag `eval-v1`** without a recorded reason and repeated runs.
