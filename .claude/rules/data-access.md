---
alwaysApply: true
description: Specific repositories are mandatory (report sections 5.4.2 and 5.7); generic repositories are forbidden.
---

# Data Access Rules

Overrides the kit's ban on repositories, including the guidance and examples in the `ef-core` and `error-handling` material.

- **Repository is mandatory,** with specific interfaces named after what they serve (`ISessionRepository`, `IOccupancyEventStore`, `IAvailabilityReadModel`).
- **Never a generic repository:** no `IRepository<T>`, no generic base class behind the interfaces.
- **Interfaces live in `Application`** and never expose `IQueryable`, `DbContext`, `BsonDocument` or Redis types.
- **Endpoints and use cases never use `DbContext` or a database client directly.**
- **The transaction boundary is an `Application` abstraction.** Entities, audit entry and outbox message commit together.
- **EF Core stays inside `Infrastructure.Postgres`.** Read-only queries use `AsNoTracking()` or projection. `ExecuteUpdateAsync` and `ExecuteDeleteAsync` must not bypass audit, outbox or the concurrency token.
- **Optimistic concurrency** uses `xmin` in PostgreSQL; other implementations give the same observable behaviour (`stale-version`, one winner on concurrent close).
- **Reports read summary tables or collections only.**
