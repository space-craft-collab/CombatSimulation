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
  another silo.[^observer-expiry]
- **A renewal closes the gap.** Rounds played between a crash and
  the renewal reached no observer. The grain answers a renewal
  with where the battle stands, and the relay brings its watchers
  up to date if they are behind.
- **An ended battle is read from the cold store.** Its grain has
  handed over and cleared its state ([ADR-0003]) and answers like
  a battle that never existed. The relay then reads the final
  state the way `GET /battles/{id}` does, sends it to its watchers
  and ends the subscription.
- The observer interface sits with the grain interfaces in
  `Battles.Grains.Abstractions` ([ADR-0005]). Its messages are
  types of their own there, made for the Orleans serializer: the
  hub's messages are internal to `Battles` and use its domain
  types. The relay maps one onto the other.
- **A connection stays on its replica through session affinity.**
  In Azure the frontend and the API share one address, and the
  ingress routes by path (`/api` to the host). The affinity cookie
  is then a first-party one, and SignalR keeps its negotiation and
  its fallback transports.[^sticky][^same-origin]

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
  - A client that reconnects right after a crash may find its
    battle unreachable for some seconds. SignalR's default
    reconnect gives up after ~42 seconds and restores the
    connection only, so the frontend extends reconnect attempts
    to 2 minutes (matching the cold-start budget), shows an
    offline status meanwhile, and repeats a failed `Watch`.
- **Neutral / follow-ups:**
  - Whether session affinity also holds behind the routing by path
    is not documented;[^affinity-paths] the trial run in Azure checks it. If it
    does not, the client connects over WebSockets without
    negotiating, which needs no affinity but has no fallback
    transport.
  - The default renewal interval is 10 seconds and the grain
    expires unrenewed observers after 45 seconds (both
    configurable under `Battles:Timing`).

## Alternatives considered

- **Azure SignalR Service** — rejected: the least code, but one
  more Azure service to depend on, and harder to run locally and
  in CI.
- **Redis backplane** — rejected: proven and easy to run locally,
  but a cache that bills around the clock (about €15 a month for
  the smallest one, December 2026)[^redis-price] for this one
  purpose.

## References

- [ADR-0002]: the co-hosted silo and its hub context
- [ADR-0003]: the hand-over that clears an ended battle
- [ADR-0004]: how the browser reaches the API
- [ADR-0005]: where grain interfaces live
- [ADR-0007]: round deltas over SignalR
- [ADR-0015]: the deployment this has to fit

[ADR-0002]: 0002-orleans-cohosted.md
[ADR-0003]: 0003-no-outbox.md
[ADR-0004]: 0004-sveltekit-frontend.md
[ADR-0005]: 0005-inter-module-services.md
[ADR-0007]: 0007-turn-based.md
[ADR-0015]: 0015-deployment.md

[^observer-expiry]: Checked 2026-12-26, docs:
    [Observers](https://learn.microsoft.com/en-us/dotnet/orleans/grains/observers).
    "Active clients should resubscribe on a timer to keep their
    subscriptions active."
[^sticky]: Checked 2026-12-26, docs:
    [ASP.NET Core SignalR production hosting and scaling](https://learn.microsoft.com/en-us/aspnet/core/signalr/scale),
    section "Sticky sessions". "SignalR requires the same server
    process handle all HTTP requests for a specific connection."
[^same-origin]: Checked 2026-12-26, code:
    `frontend/src/lib/arena/battle-hub.ts` connects with
    `withCredentials: false`. That does not stop the affinity cookie:
    `FetchHttpClient` of `@microsoft/signalr` 10.0.11 then asks for
    `same-origin` credentials, and a shared address is one origin.
[^affinity-paths]: Unverified 2026-12-26: neither
    [Session affinity](https://learn.microsoft.com/en-us/azure/container-apps/sticky-sessions)
    nor
    [Rule-based routing](https://learn.microsoft.com/en-us/azure/container-apps/rule-based-routing)
    mentions the other. Part 4 of the roadmap's checklist checks it.
[^redis-price]: Checked 2026-12-26, calculated from the
    [Azure Retail Prices API](https://prices.azure.com/api/retail/prices),
    West Europe, 730 hours: Azure Cache for Redis Basic C0 at
    €0.0201 an hour is €14.67, Azure Managed Redis B0 at €0.0173 is
    €12.63.
