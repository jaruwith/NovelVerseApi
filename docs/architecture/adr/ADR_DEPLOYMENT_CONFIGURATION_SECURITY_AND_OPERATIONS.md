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

## Deployment C2 implementation refinement

Beta uses PostgreSQL password credentials stored as separate Key Vault secrets
for runtime and migration roles. This is a deliberate phased choice: the current
Npgsql registration uses a static connection string and has no Entra token
refresh provider. Entra database authentication remains a future hardening path,
not an implemented claim.

Two environment-scoped Key Vaults use Azure RBAC, disable public access, and are
reached through private endpoints. The API identity receives Secrets User only
on the runtime vault; the migration identity receives it only on the migration
vault. Both receive ACR Pull. The frontend pull identity receives ACR Pull only
and cannot read application secrets. No secret value is provisioned by IaC.

The current JWT implementation accepts one active symmetric signing key. C2
therefore defines a Key Vault provisioning contract and coordinated restart/
session policy boundary, but does not claim overlap validation for two JWT keys.
Adding multiple JWT validation keys requires a separately reviewed application
change before any zero-disruption rotation promise. Notifications cursors already
support one current key plus a bounded previous-key set and retain the approved
overlap sequence.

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
