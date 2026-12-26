# ADR-0015: Released by tag, scaled to zero

- **Status:** Proposed
- **Date:** 2026-12-26
- **Deciders:** aha (solo maintainer)

## Context

The project runs on Azure Container Apps ([ADR-0001]): the host
with its silo, and the frontend as a second app ([ADR-0004]).
Open so far were what triggers a deployment, where the images
come from, who migrates the database and how many replicas run.

It is a showcase with few visitors, paid for privately. It should
cost next to nothing while nobody plays, and the repository is
public. [ADR-0002] names both scale-to-zero and at least two
replicas; the two exclude each other.

## Decision

**Scaling**

- Both apps **scale to zero** and run **at most two replicas**.
  The upper limit also caps what an attack can cost.
- Two silos run under load or for a demonstration, not all the
  time.

**Release**

- A **version tag** (`v0.5.0`) releases: GitHub Actions tests,
  builds the images, stores them under that version and deploys
  them. A push to `main` tests and builds the images, and
  publishes nothing.
- A tag is never moved; a fix is a new version. The version
  number comes from the tag.
- A manual run deploys a version that already exists, which is
  also the way back to an older one.
- Images live in the **GitHub Container Registry**.

**Database**

- The migrations of all modules run as EF Core **migration
  bundles** in a Container Apps **job**, before the new version
  starts. If the job fails, the deployment stops and the old
  version keeps running.
- A migration must leave the version before it working. Removing
  a column takes two releases.

**Access**

- GitHub signs in to Azure with a short-lived token (OpenID
  Connect); it never reaches the database.
- The apps and the job use **managed identities** for Azure SQL
  and Table Storage. Only the job may change the schema.

## Consequences

- **Positive:**
  - Little traffic stays inside the monthly free grants of
    Container Apps and the free Azure SQL database.
  - No password for Azure, SQL or storage in the repository, the
    images or GitHub.
  - What is online always has a version, and a way back.
- **Negative:**
  - The first visitor after a pause waits for a replica and the
    database to wake up.
  - No replica, no reminders: an abandoned battle ends only once
    somebody wakes the app.
  - Going back to an older version does not take the schema back.
- **Neutral / follow-ups:**
  - If the cold start is too slow, one replica can stay up, for
    roughly €12 to €43 a month (December 2026).
  - Azurite and the SQL Server container stay the stores for
    development and CI, reached by connection string.

## Alternatives considered

- **At least two replicas** — rejected: a restart would go
  unnoticed, for roughly €26 to €92 a month.
- **Deploying every push to `main`** — rejected: a push says that
  something changed, not that it should be online.
- **Building in Azure** — rejected: it needs an Azure Container
  Registry with a monthly price, while the tests run on GitHub
  anyway.
- **Migrating when the host starts** — rejected: replicas would
  race each other, and the app would need the right to change
  the schema.
- **Migrating from GitHub Actions** — rejected: the database
  would have to accept connections from GitHub.

## References

- [ADR-0001]: the modular monolith on Container Apps
- [ADR-0002]: the co-hosted silo
- [ADR-0004]: the frontend as a second Container App
- [ADR-0014]: round deltas between the silos

[ADR-0001]: 0001-modular-monolith.md
[ADR-0002]: 0002-orleans-cohosted.md
[ADR-0004]: 0004-sveltekit-frontend.md
[ADR-0014]: 0014-orleans-backplane.md
