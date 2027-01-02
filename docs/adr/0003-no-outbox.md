# ADR-0003: No transactional outbox for hot→cold handoff

- **Status:** Accepted (2026-11-21)
- **Date:** 2026-05-16
- **Deciders:** aha (solo maintainer)

## Context

When a battle completes, the `LiveBattleGrain` must

1. write a snapshot to Azure SQL (cold path via EF Core),
2. report a decided outcome to `IPlayerStatsService`,
3. clear its hot state, and
4. deactivate itself.

The grain's state lives in Azure Table Storage (hot path); the
snapshot lives in Azure SQL — two storage systems, so there is
no single transaction across them. Making the full handoff
crash-safe takes two pieces:

- **Source side (hot → cold):** a persistent Orleans reminder
  (or retry loop) driven from the completed grain state that
  retries an idempotent SQL write until it commits. This covers
  a crash between saving the final round in Table Storage and
  writing the snapshot to SQL.
- **Cold side (transactional outbox):** inside the cold-path
  SQL transaction, write a `BattleCompleted` entry to an outbox
  table alongside the snapshot; a background worker then
  delivers it at-least-once to run the follow-up work (updating
  player stats and clearing the hot state in Table Storage).

A SQL outbox alone only protects everything *after* the SQL
commit, not the hop from Table Storage into SQL. Together, both
pieces guarantee the handoff completes even if the silo crashes
at any point mid-handoff.

Azure Table Storage has no time-to-live: a row stays until
someone deletes it, and Orleans does not delete grain state on
deactivation. Without an explicit clear, every battle would
leave its battle row and one row per monster instance behind
for good.

The repo is a showcase, not a payments system. The "lost"
event would mean a completed battle whose snapshot is missing
from the cold store — recoverable from logs / grain state
history, not a money problem.

## Decision

**Skip the outbox.** The grain writes the snapshot
synchronously on completion, reports the result to
`IPlayerStatsService`, then clears its hot state and
deactivates (see below). The hand-over runs at most once: if
the silo crashes after the battle completes but before the
snapshot is written, or the write fails, nothing retries it
and the snapshot is missing from the cold store.

This trade-off is documented in this ADR so reviewers see it
was a conscious choice, not an oversight.

**The writer is a concrete class, not an interface.** The grain
injects `BattleSnapshotWriteRepository` from the module's
`Infrastructure/` folder directly. There is one implementation
and no second one in sight, and the grain tests run against a
real SQL Server anyway ([ADR-0011]), so an
`IBattleSnapshotWriter` would be the test-only interface
[ADR-0010] rules out. The one path a stub would serve, a failed
write, is tested against SQL Server too: the test stores a
snapshot under the battle's id first, so the grain's insert
fails on the primary key. That is why the write is
deliberately **not idempotent** — a duplicate id is an error,
not a no-op; with no replay job there is no second legitimate
write to absorb.

**Hot state lives only as long as the battle.** Table Storage
is the store for *live* battles; the cold store owns finished
ones. The completion sequence is:

1. Write the snapshot to the cold store, then report a decided
   battle to `IPlayerStatsService` (bots are not counted; a
   human's win or loss against a bot is).
2. On success of both, clear the hot state — the battle
   grain's own and its monster-instance grains'
   (`ClearStateAsync`).
3. Deactivate.

If step 1 throws, the rest is skipped and the failure is logged:
the final result then stays in the hot state, which is what a
replay would read. A cleared grain reads as `Created`, the same
as an id that never existed, so:

- the arena's battle list drops `Created` entries as well as
  `Completed` ones, and
- `GET /battles/{id}` falls back to the cold store for a
  completed battle; it returns 404 only when neither store
  knows the id.

## Consequences

- **Positive:**
  - One fewer table, one fewer worker, one fewer thing to test.
  - Hot→cold path is a single straight-line call — easy to
    read in a code review.
- **Negative:**
  - A silo crash between the round that completes the battle
    and the snapshot write — or a failed write — loses the
    cold-path write. The grain state still has the final
    result, so a manual replay job could recover it — not
    built.
  - If the stats report fails after the snapshot is stored, the
    hot state stays although the cold store already has the
    snapshot. A replay would have to skip the write, since a
    second insert fails on the primary key; with no replay job
    built, that battle simply stays uncounted.
  - Not suitable as-is for a workload where missing the cold
    write has business consequences.
  - A crash between the snapshot write and the clear leaves the
    battle's hot rows behind. They are harmless — the cold
    store already has the result — but nothing sweeps them up;
    a cleanup job is not built.
  - Reading one battle now spans two stores (hot first, cold as
    the fallback).
- **Neutral / follow-ups:**
  - If the project ever evolves into something where lost
    snapshots matter, add a hot-side retry reminder plus an
    outbox in the `Battles` module only — no other module is
    affected.

## Alternatives considered

- **Transactional outbox (+ hot-side retry reminder)** —
  rejected: full implementation (reminder for the hot→cold hop,
  outbox table, dispatcher, dedup, retry policy, idempotency
  keys) costs days for a benefit the showcase doesn't need.
- **Write the snapshot first, then store the completing round
  in grain state** — rejected: shifts the failure window but
  doesn't remove it; harder to reason about than the
  straight-line version.
- **Keep the hot state forever** — rejected: Table Storage has
  no TTL, so the battle and monster rows would grow without
  bound and duplicate what the cold store already holds.
- **Clear after a retention period** (a per-battle reminder,
  e.g. one hour after completion) — rejected: one more reminder
  per battle for a window the cold-store fallback already
  covers.

## References

- Chris Richardson, "Pattern: Transactional outbox"
- [ADR-0005]: Service interfaces — the snapshot writer is
  Battles-internal (the grain calls it within the module); the
  cross-module call is `IPlayerStatsService`.
- [ADR-0010]: Delegate test seams — why the writer has no
  interface.
- [ADR-0011]: SQL Server required — the tests write to a real
  cold store, which makes the failure path testable without a
  stub.

## Amendments

- **2027-01-02:** Clarified the two-step handoff boundary: a
  SQL outbox alone only covers follow-up work after the SQL
  commit (player stats update and hot-state cleanup), while the
  initial hot→cold hop from Table Storage to SQL would also
  require a source-side retry mechanism (e.g. a persistent
  Orleans reminder).

[ADR-0005]: 0005-inter-module-services.md
[ADR-0010]: 0010-delegate-test-seams.md
[ADR-0011]: 0011-sql-server-required.md
