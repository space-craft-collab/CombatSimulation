# Architecture Decision Records

Lightweight [MADR](https://adr.github.io/madr/)-style ADRs. One
file per decision, numbered sequentially. Use
[`0000-template.md`](0000-template.md) as the starting point for
new entries.

## Index

| #    | Title                                                                | Status   |
|------|----------------------------------------------------------------------|----------|
| 0001 | [Modular monolith over microservices](0001-modular-monolith.md)      | Accepted |
| 0002 | [Orleans silo co-hosted with the web host](0002-orleans-cohosted.md) | Accepted |
| 0003 | [No transactional outbox for hot→cold handoff](0003-no-outbox.md)    | Accepted |
| 0004 | [SvelteKit + Svelte 5 for the frontend](0004-sveltekit-frontend.md)  | Accepted |
| 0005 | [Inter-module communication via service interfaces](0005-inter-module-services.md) | Accepted |
| 0006 | [NLog for structured logging](0006-nlog-logging.md)                  | Accepted |
| 0007 | [Turn-based interaction model](0007-turn-based.md)                   | Accepted |
| 0008 | [Split the Shared layer: Kernel + Infrastructure](0008-shared-layer-split.md) | Accepted |
| 0009 | [Per-module internal structure: vertical slices](0009-module-internal-structure.md) | Accepted |
| 0010 | [Function-delegate test seams instead of test-only interfaces](0010-delegate-test-seams.md) | Accepted |
| 0011 | [Require SQL Server for the cold path, in tests too](0011-sql-server-required.md) | Accepted |
| 0012 | [Combat rules: abilities with cooldowns, no dice](0012-combat-rules.md) | Accepted |
| 0013 | [Bot difficulty: an Easy bot is weakened on entry](0013-bot-difficulty.md) | Accepted |
| 0014 | [Grain observers carry round deltas between silos](0014-orleans-backplane.md) | Proposed |
| 0015 | [Released by tag, scaled to zero](0015-deployment.md) | Proposed |

## Diagrams

Interactive HTML diagrams live in [`../diagrams/`](../diagrams/):

- [`project-dependencies.html`](../diagrams/project-dependencies.html) —
  interactive SVG project reference graph (frontend + one project
  per backend module, with the `Battles.Grains.Abstractions` split)
  (ADR-0004, ADR-0005, ADR-0008, ADR-0009, ADR-0014).
- [`battle-data-flow.html`](../diagrams/battle-data-flow.html) —
  interactive swimlane sequence diagram of a battle from setup
  through round resolution, cross-silo relay and SQL hand-over
  (ADR-0003, ADR-0005, ADR-0007, ADR-0014).
- [`hot-cold-storage.html`](../diagrams/hot-cold-storage.html) —
  battle lifecycle across the hot (Orleans/Table Storage) and cold
  (EF Core/Azure SQL) paths (ADR-0003, ADR-0007, ADR-0014).

## Conventions

- Filenames: `NNNN-short-kebab-title.md`, four-digit prefix.
- Status values: `Proposed`, `Accepted`,
  `Superseded by ADR-XXXX`, `Deprecated`.
- An ADR is promoted to `Accepted` once code commits to it.
  ADRs still `Proposed` are edited in place as the design
  settles; the supersede workflow below only kicks in once an
  ADR is marked `Accepted`.
- Never change an `Accepted` ADR's core decision in place.
  If a decision changes, write a new ADR and mark the old one
  `Superseded`.
- Factual fixes and non-breaking detail updates are edited
  directly in the ADR's text so the document never contradicts
  itself. Record each change briefly with its date in an
  `## Amendments` section at the end of the ADR.
- Cross-link related ADRs by relative path.
