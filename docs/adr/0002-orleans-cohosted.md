# ADR-0002: Orleans silo co-hosted with the web host

- **Status:** Accepted (2026-10-26)
- **Date:** 2026-05-16
- **Deciders:** aha (solo maintainer)

## Context

Microsoft Orleans is the centrepiece of this showcase. Two
hosting shapes are common:

1. **Co-hosted** — `UseOrleans()` on the same
   `WebApplicationBuilder` as the ASP.NET host. Web requests and
   grain calls share the process.
2. **Separate silo service** — silo runs in its own deployable,
   the API tier talks to it through `IClusterClient` over the
   network.

The project ships as a modular monolith ([ADR-0001]) on Azure
Container Apps with scale-to-zero. The hot-path workload (live
battles) is the same code that serves the REST/SignalR
endpoints, so most grain calls would otherwise hop through
SignalR → API → silo → back.

## Decision

**Co-host the Orleans silo with the ASP.NET Core host** in a
single process. Web endpoints obtain the local `IGrainFactory`
through DI and call grains in-process. Cluster membership still
uses Azure Table Storage so the deployment scales horizontally
to multiple silos in Phase 5.

## Consequences

- **Positive:**
  - One Dockerfile, one container, one deployment unit — keeps
    the modular-monolith promise intact.
  - Grain calls from API endpoints have no network hop.
  - Phase 5 multi-silo work only adds replicas; no new service
    boundary to define.
- **Negative:**
  - Web request CPU competes with grain CPU. Acceptable for a
    showcase workload, would be revisited under real load.
  - Silo restart = API restart. Mitigated by running ≥2
    replicas once Phase 5 lands.
- **Neutral / follow-ups:**
  - Cluster membership provider is Azure Table Storage (see
    Phase 3 / 5 work). Grain state and reminders use the same
    account: grain state is key-value, so Table Storage fits
    without schema or migrations, and the hot path adds no
    store beyond the one membership needs. Without a
    connection string, the silo runs alone on localhost and
    keeps both in memory ([ADR-0011]). Keeping hot state out of the
    cold-path SQL database has a price: no transaction spans
    both stores ([ADR-0003]).
  - The `Battles` module is the only module that holds an
    `IGrainFactory`; other modules never see Orleans types
    directly ([ADR-0005]).
  - Grains push round deltas through the SignalR hub context
    of their own process ([ADR-0007]). Once several silos run
    (Phase 5), a SignalR backplane carries a delta to a
    watcher connected to another replica.

## Alternatives considered

- **Separate silo service** — rejected: doubles deployment
  surface and idle cost without a workload that justifies it.
- **In-cluster client only** — rejected: still needs the silo
  somewhere; we would lose the local-call shortcut.

## References

- Orleans docs: "Hosting an Orleans application"
- [ADR-0001]: Modular monolith

## Corrections

- **2026-12-26:** the text named `IClusterClient` as what the
  endpoints and the `Battles` module use to reach a grain. The
  code takes `IGrainFactory`, the narrower interface: it only
  hands out grain references, which is all a co-hosted caller
  needs. The decision itself is unchanged.
- **2026-12-26:** the consequences expect at least two replicas
  from Phase 5 on, which contradicts the scale-to-zero of the
  context. [ADR-0015] settles it: scale to zero, two replicas at
  most. [ADR-0014] describes the backplane. Co-hosting itself is
  unchanged.
- **2026-12-26:** the consequences said that clustering is
  localhost until Phase 5. It now follows the Table Storage
  connection string, as grain state and reminders do. The
  decision itself is unchanged.

[ADR-0001]: 0001-modular-monolith.md
[ADR-0003]: 0003-no-outbox.md
[ADR-0005]: 0005-inter-module-services.md
[ADR-0007]: 0007-turn-based.md
[ADR-0011]: 0011-sql-server-required.md
[ADR-0014]: 0014-orleans-backplane.md
[ADR-0015]: 0015-deployment.md
