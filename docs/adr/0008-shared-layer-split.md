# ADR-0008: Split the Shared layer into Kernel and Infrastructure

- **Status:** Accepted (2026-09-22)
- **Date:** 2026-05-24
- **Deciders:** aha (solo maintainer)

## Context

The modular monolith ([ADR-0001]) needs shared assemblies that
every module can build on without coupling modules to each other.
Inter-module *contracts* are handled per-module ([ADR-0005]), so
this ADR concerns only the genuinely cross-cutting shared code.

The risk with a single `Shared.Kernel` is that it becomes a
god-package: if it holds both dependency-light domain primitives
**and** concrete infrastructure (EF Core, Orleans, Azure SDKs),
then every module's Domain project transitively drags heavy infra
dependencies in, and the layering rots.

## Decision

Split the shared layer into **two** assemblies with a strict
dependency direction:

- **`Shared.Kernel`** — the place for dependency-light
  primitives such as a `Result<T>`, domain base types or guard
  helpers, once several modules need one. Empty so far. **No EF
  Core / Orleans / Azure references.** Referenced by the module
  project (its `Domain` and `Features` folders) and the
  `AppHost`.
- **`Shared.Infrastructure`** — concrete cross-cutting infra:
  base `DbContext` conventions, common EF mappings, NLog +
  OpenTelemetry registration extensions. References EF Core,
  NLog, and OpenTelemetry. Referenced by the module project
  (its `Infrastructure` folder) and the `AppHost`.

Inter-module service interfaces and DTOs live in per-module
`<Module>.Contracts` projects — see [ADR-0005], not here.

Each module is a **single project** ([ADR-0009]); the layers below
are folders within it, and the direction between them is enforced
by an architecture test rather than csproj edges:

```
Domain (folder)         → Shared.Kernel, own and consumed <module>.Contracts
Features (folder)       → Shared.Kernel, own and consumed <module>.Contracts
Infrastructure (folder) → Shared.Kernel, Shared.Infrastructure,
                          own and consumed <module>.Contracts
```

At the project level the module therefore references
`Shared.Kernel`, `Shared.Infrastructure`, and the
`<Module>.Contracts` of each consumed module. The `Battles`
project additionally references `Battles.Grains.Abstractions` —
the grain interfaces plus the `Microsoft.Orleans.Sdk` dependency
they require. That Orleans reference deliberately stays out of
`Shared.Kernel` and the plain `*.Contracts` projects; see
[ADR-0005].

## Consequences

- **Positive:**
  - `Shared.Kernel` stays free of infra packages, so Domain
    projects compile against a small, stable surface.
  - Cross-cutting infra wiring (logging, tracing, persistence
    conventions) lives in one place instead of being copy-pasted
    across module Infrastructure projects.
  - The cross-project layering is visible in the `.csproj`
    references — reviewers can see it at a glance. The
    intra-module layering is enforced by an architecture test
    instead ([ADR-0009]).
- **Negative:**
  - One more project to maintain than the original two-assembly
    plan.
  - Requires discipline to keep infra packages out of
    `Shared.Kernel`; an accidental EF reference there would defeat
    the purpose.
- **Neutral / follow-ups:**
  - If `Shared.Infrastructure` itself grows into a grab-bag,
    revisit and split by concern (e.g. `*.Persistence`,
    `*.Observability`).

## Alternatives considered

- **Single `Shared.Kernel` holding everything** — rejected:
  becomes the god-package the plan explicitly warned against;
  pollutes Domain projects with infra dependencies.
- **No shared infra; duplicate wiring per module** — rejected:
  repeated NLog/OTEL/EF setup across modules drifts out of sync.
- **Push infra wiring into the `AppHost` only** — rejected:
  the `AppHost` would need to know each module's internals;
  module Infrastructure projects still need shared base types.

## References

- [ADR-0001]: Modular monolith
- [ADR-0005]: Per-module Contracts projects — inter-module
  contracts live there, not in the Shared layer.
- [ADR-0006]: NLog for structured logging — wiring lives in
  `Shared.Infrastructure`.
- [ADR-0009]: Per-module internal structure — the layers above are
  folders in one module project, enforced by an architecture test.

## Corrections

- **2026-11-21:** the description of `Shared.Infrastructure`
  no longer lists Azure Table Storage / Orleans wiring or an
  Orleans reference. That wiring was never built there: it
  lives in the `AppHost`, the composition root, so no module
  picks up Orleans through the shared layer ([ADR-0005]). The
  decision itself is unchanged.
- **2026-12-26:** the layer table allowed a `.Contracts`
  reference to `Features` only. `Domain` and `Infrastructure`
  use them too: the combat rules take `Element` and
  `AbilityEffect` from `Catalog.Contracts`, and the EF
  configurations take the id length from `Players.Contracts`. A
  copy of those types per module would only have to be kept in
  step. The contracts carry no framework, which an architecture
  test checks, so `Domain` stays free of infrastructure. The
  decision itself, the split into two assemblies, is unchanged.
- **2026-12-26:** `Shared.Kernel` was described by types it
  never got (`Result<T>`, `Entity`, `ValueObject`,
  `AggregateRoot`). It holds no code yet, because no primitive
  is needed by several modules; the project stays as the place
  for one. The decision itself is unchanged.

[ADR-0001]: 0001-modular-monolith.md
[ADR-0005]: 0005-inter-module-services.md
[ADR-0006]: 0006-nlog-logging.md
[ADR-0009]: 0009-module-internal-structure.md
