# ADR: Deployment Configuration, Security, and Operations

- Status: Accepted for implementation planning
- Date: 2026-08-08
- Baseline: `v1.4.0-alpha.1`

## Context

NovelVerse requires database and JWT secrets, shared cursor HMAC keysets, exact
CORS origins, worker/rate settings, backups, observable background processing,
dead-letter operations, privacy orchestration, and safe key rotation. Current
local configuration uses JSON, User Secrets/environment conventions, and a
process-local limiter; there is no Production secret, monitoring, or runbook
implementation.

## Decision

Use Key Vault as the authoritative Production secret store and Managed Identity
for workload access. Inject secrets as references/environment configuration
without putting values in source, images, build arguments, logs, telemetry, or
`NEXT_PUBLIC_*`. Keep operational settings in reviewed environment configuration
and fail startup/readiness closed when required values are missing or invalid.

All API replicas in an environment receive the same versioned Notifications
cursor keyset. Rotation distributes an accepted old/new set, verifies every
replica, switches the issuing key, preserves the old key for a policy-defined
overlap/rollback window, then retires it with an audit record.

Beta retains one API replica because current rate limiting is per process.
Production requires a shared gateway/Redis-compatible limiter before horizontal
API scale. It must preserve actor/policy partitioning, zero queue, `Retry-After`,
and no downstream work for rejected requests.

Use privacy-safe central metrics/logs/traces, owned alerts, encrypted managed
backup/PITR, isolated restore exercises, an authoritative durable account-
deletion workflow, and an internal bounded audited dead-letter replay job/tool.
No replay or operational toggle is public HTTP surface.

## Consequences

- Secret provisioning/rotation and configuration revision ownership must be
  assigned before Beta; exact cadence and overlap remain policy.
- Numeric SLO/SLA, alert, retention, RPO/RTO, legal-hold, and staffing values are
  not invented by architecture and remain launch approvals.
- Backup restore must reapply the deletion ledger before exposure because a
  backup can contain data already deleted from primary.
- API liveness must not depend on PostgreSQL; separate readiness must check it.
- Local filesystem media is not valid on an ephemeral Production container and
  requires a durable storage decision before media-enabled Beta.

## Security invariants

- Non-root, minimal, pinned images; least-privilege registry, database, Key Vault,
  and deployment roles.
- Private PostgreSQL/secret access, HTTPS-only public ingress, exact CORS, and
  trusted proxy configuration.
- No UserId/JWT/cookie/cursor/key/private body/moderation evidence in telemetry.
- Development/test/evidence hooks and public development documentation are
  disabled outside Development.
- No policy duration, legal authority, or Production readiness is implied by this
  ADR.
