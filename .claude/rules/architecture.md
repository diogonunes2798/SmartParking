---
alwaysApply: true
description: Layered solution with persistence variants H, V-PG and V-MG selected by configuration.
---

# Architecture Rules

Replaces the kit's `architecture.md`. Project rules take precedence over kit rules, skills and examples.

- **Layered solution:** `Domain` <- `Application` <- `Infrastructure.{Postgres,Mongo,Redis}` <- `Api`, `Workers`. No modular slices.
- **`Domain` references nothing.** No persistence or ASP.NET packages.
- **`Application` owns the use cases and every persistence and messaging interface.** Infrastructure projects implement them.
- **One variant setting:** `Persistence:Variant` = `H` | `VPG` | `VMG`.
- **Variant selection happens only in dependency injection composition.** No `if (variant)` in `Domain`, `Application` or endpoints.
- **Variant parity:** same API, contracts, validation, functional tests and durability guarantees. Never optimise H without assessing the equivalent change in V-PG and V-MG.
- **One `IEndpoint` per feature, returning `TypedResults`.** No MediatR.
- **`internal sealed` by default.** Architecture tests enforce dependency direction.
