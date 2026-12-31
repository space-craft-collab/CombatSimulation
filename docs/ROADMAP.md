# Project Roadmap

Phased delivery plan for Orleans Monster Arena. Each phase is
one line; the current phase is expanded into a checklist with a
definition of done. The ADRs in [`adr/`](adr/) are the
authoritative source for *architecture* — this file only
sequences the work.

Finished phases are not kept here. What they delivered is in
the [`CHANGELOG`](../CHANGELOG.md); their checklists are in
this file's history ([Phases 1–3][full-roadmap],
[Phase 4.5][roadmap-4.5], [Phase 4][roadmap-4]).

## Phases at a glance

- **Phase 0 — Foundations & ADRs** ✅ done
  Repo scaffolding, coding standards, build/package config,
  ADRs 0001–0009, architecture diagrams.
- **Phase 1 — Walking skeleton** ✅ done
  Compilable, runnable, CI-green solution that establishes the
  full project graph. No domain logic yet.
- **Phase 2 — Orleans embedded** ✅ done
  Co-hosted silo ([ADR-0002](adr/0002-orleans-cohosted.md)),
  first grains (`IArenaGrain`, `ILiveBattleGrain`,
  `IMonsterInstanceGrain`), rule-based bot opponent and
  turn-based round loop ([ADR-0007](adr/0007-turn-based.md)),
  SignalR round deltas.
- **Phase 3 — Persistence (hot/cold)** ✅ done
  Azure Table Storage grain state + EF Core cold store, hot→cold
  snapshot bridge ([ADR-0003](adr/0003-no-outbox.md)).
  Completes the MVP.
- **Phase 4 — Frontend** ✅ done
  SvelteKit + Svelte 5 runes on `adapter-node`, with a Kiota
  client generated from the committed OpenAPI document
  ([ADR-0004](adr/0004-sveltekit-frontend.md)). A visitor
  picks a nickname, an arena and a team, and fights the bot
  (Normal or Easy, [ADR-0013](adr/0013-bot-difficulty.md))
  or waits for a human, round by round over SignalR; a
  dashboard shows each player's record. Vitest and
  Playwright run in CI.
- **Phase 4.5 — Combat depth** ✅ done
  Elements, three abilities per monster with cooldowns, status
  effects, six species, a bot with a team of its own, and a
  balance simulator whose guard rails hold the numbers
  ([ADR-0012](adr/0012-combat-rules.md)). Inserted while
  Phase 4 was under way, so the rest of the frontend is built
  on the final battle model; numbered 4.5 so the later phases
  keep the numbers the ADRs refer to.
- **Phase 5 — Scale-out** ⬅ current
  Multi-silo on Azure Container Apps, cluster membership over
  Table Storage, Orleans as the backplane so round deltas reach
  watchers connected to another silo
  ([ADR-0014](adr/0014-orleans-backplane.md)), and the first
  public deployment ([ADR-0015](adr/0015-deployment.md)).
- **Phase 6 — Auth & accounts**
  JWT bearer auth + ASP.NET Core Identity (cold-path EF store),
  player accounts, protected SvelteKit routes
  ([ADR-0004](adr/0004-sveltekit-frontend.md)). No login wall:
  guest play (nickname, vs bot) keeps working without an
  account; accounts add to it, they never gate it.
- **Phase 7 — Observability**
  OTEL (wired since Phase 1) → Grafana stack
  (Alloy/Tempo/Loki/Prometheus); retire NLog.
- **Phase 8 — AI opponents**
  Per-turn Claude API call inside the round budget replaces
  the Phase 2 rule-based bot strategy
  ([ADR-0007](adr/0007-turn-based.md)).

Phases 6+ are indicative and will be detailed when reached.

## Phase 5 — Scale-out

**Goal:** the game is online under a public address, costs next
to nothing while nobody plays, and a battle does not care which
replica it runs on or whether that replica survives.

The order is on purpose: everything the trial run needs is built
and proven locally first, the migrations above all, since outside
Development the host does not migrate. The trial run then shows
whether the silos find each other in Azure before the game is made
ready for the public.

### Checklist

**1. Several silos, locally**

- [x] Clustering over Table Storage when its connection string
      is set, localhost otherwise, like grain state and
      reminders
- [x] A battle that has only bots left survives a crash: a grain
      timer drives it, which dies with its silo. A reminder is
      the safety net
- [x] Test with two silos on Azurite: one is killed in
      mid-battle, the battle goes on from its last stored round

**2. Backend image**

- [x] Multi-stage `Dockerfile` for the AppHost: runtime image
      only, no root; the silo leaves the cluster cleanly when
      the container is stopped
- [x] CI builds this image and the frontend's runtime image on
      every push, without publishing them

**3. Backplane and migrations**

- [x] The relay of
      [ADR-0014](adr/0014-orleans-backplane.md): a watcher on
      one silo follows a battle on another, also after the
      battle's silo crashed
- [x] The relay also delivers the end of a battle its grain has
      already handed over: the final state comes from SQL
- [ ] SignalR reconnects for up to 2 minutes (instead of giving
      up after ~42 s[^signalr-reconnect]) while showing an
      offline status, then stops with a reload hint; the
      frontend repeats a failed `Watch` until the battle answers
      again
- [ ] The frontend works with an API address that has a path
      (`/api`), as behind the shared address in Azure
- [ ] One migration bundle per module, in one image, built from
      the same `Dockerfile`

**4. Trial run in Azure**

- [ ] **Decision:** how the Azure resources are created (Bicep
      files in the repo, or by hand), and the region
- [ ] A workflow started by hand builds the images and pushes them
      to the GitHub Container Registry; a push to `main` still
      publishes nothing
- [ ] Make the GHCR packages public once after the first push
      (irreversible on GitHub), so Container Apps can pull them
      without credentials
- [ ] The migration image brings the empty database up to date
- [ ] Two replicas find each other and share a battle; delete
      the resources afterwards
- [ ] Frontend and API share one address, routed by path, with
      session affinity: SignalR connects with two replicas, over
      long polling too. If affinity fails there, the client uses
      WebSockets without negotiating
- [ ] Measure the cold start twice, until the page shows and until
      a battle can start, with the database paused too; check that
      an open SignalR connection keeps a replica alive

**5. Ready for the public**

- [ ] Rate limit per IP address: about 5 new battles a minute,
      10 live connections at a time, and about 120 other requests
      a minute, enough for 3–5 people behind one address (the
      arena page alone reads 15 times a minute[^arena-poll]).
      Behind the ingress the caller's address comes from the
      forwarded headers
- [ ] The frontend server passes its visitor's address on when it
      renders a page, or all visitors would share one limit. The
      host believes it only if the call proves to come from the
      frontend, by a secret kept in Azure
- [ ] The frontend server keeps the Catalog in memory: it changes
      only with a new version
- [ ] At most about 50 unfinished battles per arena, the running
      ones included: listing an arena asks every one of them
- [ ] Managed identities for Azure SQL and Table Storage; the
      migration job runs as the database's Microsoft Entra
      administrator and creates the SQL user for the host's
      identity with read and write rights only
      ([ADR-0015](adr/0015-deployment.md)). The connection
      strings stay for local use
- [ ] Opening a database connection is retried while the paused
      database wakes. Only that: a write is never repeated, so no
      win counts twice
      ([ADR-0003](adr/0003-no-outbox.md))
- [ ] `/health/ready` is asked at startup only and `/health`
      afterwards, or the checks keep the database
      awake.[^sql-sessions] The startup check allows for the
      minute a paused database needs,[^sql-resume] or Azure
      restarts the host while it waits
- [x] The arena page stops polling for open battles after
      5 minutes (with a note and a refresh button), so an idle
      tab keeps neither the host nor the paused database awake
- [ ] The start page shows without the Catalog and says that the
      server is waking up, instead of waiting or showing an error
- [ ] A note at the nickname: names are not protected, do not
      use a real one
- [ ] An imprint and a privacy page, linked from every page. Name
      and address come from the configuration, never from the
      repository

**6. Deployment**

- [ ] The workflow of part 4 becomes the release workflow: it runs
      on a version tag and deploys, and a manual run deploys an
      existing version ([ADR-0015](adr/0015-deployment.md))
- [ ] Both Container Apps, the migration job, Azure SQL (free
      offer, set to pause at its limit) and the storage account
- [ ] Budget alert at €5 a month, and an Azure alert on the SQL
      database's "Free amount remaining" so unexpected traffic is
      caught before the database pauses
- [ ] Measure the cold start again on the final deployment (until
      the page shows and until a battle can start, with the
      paused database) to verify the definition of done
- [ ] Update `SECURITY.md` once the first public release is live
      (it currently states the app is not hosted and only `main`
      is supported)

### Definition of done

- Two silos run as one cluster. Killing one in mid-battle ends
  neither the battle nor its live view, with or without a human
  left in it; tests in CI prove it.
- A version tag puts a new version online. A failed migration
  leaves the old one running, tried once on purpose.
- The game can be played under a public address, and the README
  links to it.
- No replica runs without visitors. The cold start is measured:
  the page shows in under 30 seconds, and a battle can start in
  under 2 minutes, the paused database included.
- Limits, the replica cap and the budget alert are in place, and
  neither the repository nor an image holds a password.
- ADR-0014 and ADR-0015 are Accepted.

## Carried over

Deferred by the finished phases and still open. What Phase 5
inherited is in its checklist above.

**Phase 6 — Auth & accounts**

- Player accounts, auth and protected frontend routes;
  player ids stay client-chosen strings until then, so a
  nickname is not protected.

**No phase yet**

- A sweep for hot rows a crash left behind between the snapshot
  write and the clear ([ADR-0003](adr/0003-no-outbox.md)).
- Arena rules such as "fire monsters only"
  ([ADR-0007](adr/0007-turn-based.md)). Species carry an
  element since Phase 4.5, so a rule now has something to
  check; the rule itself is still open.
- An arena bonus for its own element (fire in the volcano,
  and so on), so arenas differ in play as well as in
  looks. A rules change: it needs
  [ADR-0012](adr/0012-combat-rules.md) and the balance
  guard rails.
- A rule that ends a battle two players keep alive by only
  guarding and healing
  ([ADR-0012](adr/0012-combat-rules.md)). The turn deadline
  ends a battle nobody plays, not one played without end.
- Event-storming notes (paper, photo in the README), pending
  since Phase 0.

[full-roadmap]: https://github.com/space-craft-collab/CombatSimulation/blob/54da1cd2d0c3e3772e18a4766cfff9ca939b3087/docs/ROADMAP.md
[roadmap-4.5]: https://github.com/space-craft-collab/CombatSimulation/blob/9cb41b8d7615ea00348d290a291b887d9ad4d0ee/docs/ROADMAP.md
[roadmap-4]: https://github.com/space-craft-collab/CombatSimulation/blob/419df4f54797e449d592fd1b94c7803d41d7f904/docs/ROADMAP.md

[^signalr-reconnect]: Checked 2026-12-31, code:
    `frontend/src/lib/arena/battle-hub.ts` calls
    `withAutomaticReconnect()` with no arguments. In
    `@microsoft/signalr` 10.0.11 the default delays are 0, 2, 10
    and 30 seconds before the connection closes, and no `onclose`
    handler is registered.
[^arena-poll]: Checked 2026-12-31, code:
    `frontend/src/lib/arena/lobby.ts`, `LOBBY_REFRESH_MS` is 4,000 ms
    and `LOBBY_POLL_LIMIT_MS` is 5 minutes, only while the page is
    visible (`frontend/src/lib/arena/open-battles.svelte.ts`).
[^sql-sessions]: Checked 2026-12-26, docs:
    [Serverless auto-pause and auto-resume](https://learn.microsoft.com/en-us/azure/azure-sql/database/serverless-tier-auto-pause-resume),
    section "Auto-pause": the database pauses only with "Number of
    sessions = 0". Every check opens a connection
    (`src/Shared.Infrastructure/Persistence/ModuleDatabaseHealthCheck.cs`).
[^sql-resume]: Checked 2026-12-26, docs:
    [Serverless auto-pause and auto-resume](https://learn.microsoft.com/en-us/azure/azure-sql/database/serverless-tier-auto-pause-resume),
    section "Latency". "The latency is generally about one minute to
    auto-resume". The first connection fails with error 40613.
