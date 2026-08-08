# ADR: Deployment Migrations, Artifacts, and Promotion

- Status: Accepted; Deployment B implementation locally validated
- Date: 2026-08-08
- Baseline: `v1.4.0-alpha.1`

## Context

The Backend has 18 EF Core migrations and deliberately does not migrate on API
startup. Horizontal rollout would make startup migration race-prone and grant
schema privileges to every serving replica. The frontend currently embeds
`NEXT_PUBLIC_API_BASE_URL` at build time, while Deployment requires promotion of
the same tested artifact between environments.

## Decision

Build immutable Backend, worker/migration, and Frontend artifacts once per
reviewed commit/coordinated SemVer release. Identify each with source commit,
release version, digest, SBOM, and provenance. Scan and sign/attest them before
promotion. Environment configuration and secret references vary; source/image
content does not.

Apply migrations with one dedicated, version-aligned job using a migration-only
database identity and PostgreSQL serialization/advisory locking. It performs
database/predecessor, backup/PITR, space, and compatibility prechecks; verifies
final migration/model state; and blocks rollout on failure. API and worker
replicas never apply schema changes.

Use expand/contract database changes across releases. Each migration documents
old-code/new-schema and new-code/old-schema behavior. Destructive or irreversible
changes require a multi-release plan or approved maintenance window; routine
rollback is application rollback or forward-fix, not an assumed EF `Down`.

For the frontend, route browser API traffic through same-origin `/api`. Local
development may use an explicit absolute API base. This removes environment-
specific public origins from the production bundle and permits one frontend
image to be promoted unchanged.

## Consequences

- Deployment cannot proceed when migration preconditions or verification fail.
- The API runtime image needs neither SDK nor schema privileges.
- Deployment B selected a purpose-built .NET executable in a separate non-root
  runtime job image. A PostgreSQL session advisory lock serializes executors;
  explicit database name, exact 18-migration inventory, prefix history, and
  post-state checks fail closed.
- Next client construction must eventually support the same-origin contract;
  this ADR does not authorize that source change.
- Database rollback remains constrained by compatibility and data safety.

## Rejected alternatives

- API startup migration: rejected because of concurrency, privilege, readiness,
  and blast-radius risks.
- Rebuilding frontend per environment: rejected because tested artifact identity
  would differ across promotion.
- Routine manual Production migration: retained only as controlled recovery; it
  is too error-prone for the normal path.
