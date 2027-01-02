# Tests

The backend test suite lives in
`OrleansMonsterArena.Tests` and runs on **xUnit v3**
(self-hosting executable — run with `dotnet run`, not
`dotnet test`).

## Run them

Every test run needs a running Docker daemon: one shared
SQL Server container (`SqlServerFixture`, an assembly
fixture) serves all host-booting tests, since the
cold-path database is required
([ADR-0011](../docs/adr/0011-sql-server-required.md)).

```bash
# Everything
dotnet run --configuration Release --project tests/OrleansMonsterArena.Tests

# Fast suite only (same filter as CI's build-test job)
dotnet run --configuration Release --project tests/OrleansMonsterArena.Tests \
  -- -trait- "Category=Integration"

# Slow container-backed scenarios only (CI's integration job)
dotnet run --configuration Release --project tests/OrleansMonsterArena.Tests \
  -- -trait "Category=Integration"
```

Coverage, refreshing `docs/api/openapi.json` and
refreshing `docs/balance.md` are documented in
[`CONTRIBUTING.md`](../CONTRIBUTING.md#build-and-test).

## Layers

- **Pure domain & rule unit tests** — no host, no
  containers: combat rules (`RoundResolverTests`,
  `DamageRuleTests`, `ElementChartTests`, `MoveRuleTests`),
  bot logic (`BotStrategyTests`, `BotTeamTests`,
  `EasyHandicapTests`), `BattleRelayTests` concurrency and
  failure paths via its delegate seam
  ([ADR-0010](../docs/adr/0010-delegate-test-seams.md),
  [ADR-0014](../docs/adr/0014-orleans-backplane.md)),
  `CombatantMappingTests`, `CatalogSeedTests`, and
  backwards-compatible Orleans wire-format checks
  (`GrainStateSerializationTests`).
- **Architecture & contract guard rails** —
  `ArchitectureTests` enforces the intra-module layering
  of [ADR-0009](../docs/adr/0009-module-internal-structure.md)
  (NetArchTest), `OpenApiDocumentTests` pins
  `docs/api/openapi.json`, and `StoredFormatTests` pins
  frozen enum values and grain types.
- **Shared in-process host**
  (`[Collection("AppHost")]`) — boots one co-hosted
  `AppHost` (`AppHostFixture`, in-memory grain state +
  SQL Server cold path) for grain, HTTP, SignalR, CORS,
  seed, handover, and health tests (`BattleGrainTests`,
  `BattleEndpointTests`, `OpenBattleEndpointTests`,
  `BattleHubTests`, `BattleAbilityTests`,
  `BattleEffectTests`, `BattleDifficultyTests`,
  `BattleHandOverTests`, `BattleHistoryEndpointTests`,
  `ArenaEndpointTests`, `SpeciesEndpointTests`,
  `CatalogStoreTests`, `PlayerStatsTests`,
  `GrainContractSerializationTests`, `SiloBootTests`,
  `FrontendCorsTests`, `HealthEndpointTests`).
- **Isolated-host tests**
  (`[Collection("Integration")]`, serialized) — tests that
  boot their own `AppHost` so fixed silo ports never
  collide:
  - Fast failure & startup tests: `StorageFailureTests`
    (`FailingStorageHostFixture`),
    `HandOverStatsFailureTests`, `SqlRequiredTests`,
    `TableStorageRequiredTests`,
    `TableStorageHealthCheckTests`.
  - Slow end-to-end scenarios
    (`[Trait("Category", "Integration")]`) with their own
    Azurite containers: `HostRestartTests`,
    `HotColdBridgeTests`, `SiloCrashTests` (two silos,
    crashing a separate `AppHostProcess`),
    `SqlOutageReadinessTests`,
    `TableStorageOutageReadinessTests`,
    `ProductionErrorHandlingTests`.
- **Database migrations** — `ExactIdsMigrationTests` runs
  the `ExactIds` migrations against populated SQL
  databases on `SqlServerFixture`.
- **Balance simulation** (`Balance/`) — runs the seeded
  roster against itself on the pure rules
  (`BalanceSimulation`, `BattleSimulator`), checks
  `docs/balance.md` (`BalanceReportTests`), and enforces
  the [ADR-0012](../docs/adr/0012-combat-rules.md) guard
  rails (`BalanceGuardRailTests`).

## Shared fixtures & drivers

- `SqlServerFixture` / `AzuriteFixture` — Testcontainers
  using the image versions pinned in `compose.yaml`
  (`ComposeImages`).
- `AppHostFixture` — shared `WebApplicationFactory<Program>`
  with fast turn/join deadlines and a deterministic bot
  team draw (`FirstOfWhatIsLeft`).
- `GrainBattleDriver` & `HttpBattleDriver` (built on
  `BattleRounds` and `BattleAssert`) — drive battles to a
  condition rather than pinning HP or round counts, so
  balance retuning does not break behavioral tests.
- `Monsters` — builds fighters with round, synthetic
  numbers for pure combat-rule unit tests.

## Documentation & naming

Follow [`AGENTS.md`](../AGENTS.md):

- Name tests `Method_Scenario_ExpectedResult` with
  Arrange / Act / Assert layout.
- Document every test class, fixture, driver, and shared
  helper (including its public methods and properties)
  with `///` XML comments.
- Omit `///` on individual `[Fact]` / `[Theory]` methods
  unless context or intent is non-obvious beyond the
  method name.

## Frontend tests

Frontend unit tests (Vitest, `frontend/src/lib/arena/*.spec.ts`)
and Playwright end-to-end specs (`frontend/e2e/`) run in
containers; see [`frontend/README.md`](../frontend/README.md).
