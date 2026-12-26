# ADR-0014: Grain observers carry round deltas between silos

- **Status:** Proposed
- **Date:** 2026-12-26
- **Deciders:** aha (solo maintainer)

## Context

A battle grain pushes every stored round through the SignalR hub
context of its own process ([ADR-0002], [ADR-0007]). A hub
context knows only the connections of that process. Once Phase 5
runs several silos, the battle may be active on one replica while
a watcher is connected to another, and that watcher gets nothing.

Two things are fixed:

- The deployment scales to zero ([ADR-0015]), so a service that
  bills around the clock for the backplane alone would cost more
  than everything else.
- A client already copes with a lost delta: it notices a missing
  round, and it reads the battle again after a reconnect.

## Decision

**Orleans is the backplane.** Each silo passes the deltas on to
the connections it holds itself.

- The `Battles` module runs one **relay per process**. When the
  first local connection watches a battle, the relay subscribes
  to the battle grain as a **grain observer**; when the last one
  leaves, it unsubscribes.
- The grain notifies its observers instead of calling the hub,
  and still only **after the round is stored**. The relay hands
  the message to the SignalR group of its own process. The hub's
  routes and messages stay as they are.
- **Subscriptions live in memory and expire.** They are not part
  of the battle's stored state. The relay renews them on an
  interval, which also restores them after the battle moved to
  another silo.
- **A renewal closes the gap.** Rounds played between a crash and
  the renewal reached no observer. The grain answers a renewal
  with where the battle stands, and the relay brings its watchers
  up to date if they are behind, also when the battle ended
  meanwhile.
- The observer interface sits with the grain interfaces in
  `Battles.Grains.Abstractions` ([ADR-0005]).

## Consequences

- **Positive:**
  - No further service to pay for, configure or secure, and
    nothing new to start for development and the tests.
  - One silo and several run the same code path.
  - It shows what the project is about: Orleans.
- **Negative:**
  - More code of our own: subscribing, renewing, expiring. It
    needs tests with two silos, one of which is killed.
  - After a crash a watcher may wait up to one renewal interval
    for the next round.
- **Neutral / follow-ups:**
  - A SignalR connection has to stay on the replica it was
    negotiated with. The ingress needs session affinity, or the
    client connects over WebSockets without negotiating. Redis
    would need the same.
  - The interval is set while building the crash test.

## Alternatives considered

- **Azure SignalR Service** — rejected: the least code, but one
  more Azure service to depend on, and harder to run locally and
  in CI.
- **Redis backplane** — rejected: proven and easy to run locally,
  but a cache that bills around the clock (about €15 a month for
  the smallest one, December 2026) for this one purpose.

## References

- [ADR-0002]: the co-hosted silo and its hub context
- [ADR-0005]: where grain interfaces live
- [ADR-0007]: round deltas over SignalR
- [ADR-0015]: the deployment this has to fit

[ADR-0002]: 0002-orleans-cohosted.md
[ADR-0005]: 0005-inter-module-services.md
[ADR-0007]: 0007-turn-based.md
[ADR-0015]: 0015-deployment.md
