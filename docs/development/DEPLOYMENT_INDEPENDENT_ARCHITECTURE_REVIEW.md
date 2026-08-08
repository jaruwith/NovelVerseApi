# Deployment Independent Architecture Review

| Item | Value |
|---|---|
| Review date | 2026-08-08 |
| Review type | Adversarial second-pass architecture and documentation review |
| Coordinated baseline | `v1.4.0-alpha.1` |
| Backend baseline | `5ded7c576fd8441aa44ffbd9376f65760b35d7e3` |
| Frontend baseline | `bd3c6c7fab18dc4773900fa73f97659b18ebf4f0` |
| Scope | Deployment architecture only; no implementation or Production approval |
| Decision | PASS after architecture/document findings below were resolved |

## Reviewed inventory and method

The review re-read the actual .NET/Next project and configuration files, startup
path, health endpoint, CORS/JWT/media configuration, EF migration inventory,
Notifications cursor/worker/rate limiter/process-evidence defaults, local scripts,
frontend API base construction, package scripts/versions, ignored environment
conventions, and the Notifications Independent Final Review launch gates.

It then challenged:

- `docs/architecture/DEPLOYMENT_ARCHITECTURE.md`;
- the three Deployment ADRs;
- frontend `docs/architecture/DEPLOYMENT_FRONTEND_CONTRACT.md`;
- frontend roadmap and product-decision updates;
- current official Azure Container Apps/PostgreSQL platform documentation and
  installed Next `16.2.12` deployment/environment documentation.

The review tested each decision against single points of failure, unsafe secret
distribution, migration concurrency, schema/version skew, worker duplication and
drain, limiter multiplication, cursor key mismatch, frontend build/runtime config
mismatch, backup/deletion conflict, rollback traps, missing telemetry, unclear
operational ownership, and unnecessary platform complexity/cost.

## Findings resolved during review

### High — immutable frontend promotion conflicted with build-time API configuration

- Location: frontend Deployment contract; Backend frontend-environment section.
- Issue: `NEXT_PUBLIC_API_BASE_URL` is frozen at `next build`; per-environment
  values would produce different images and invalidate same-artifact promotion.
- Impact: an approved Staging image could differ from Production or call the wrong
  API origin.
- Resolution: selected same-origin relative `/api`, retained an explicit local
  absolute base, rejected environment rebuilds, and made any future runtime config
  a schema-limited public-only fallback.
- Status: resolved architecturally; implementation remains Deployment A/B work.

### High — horizontal API scaling multiplied process-local quotas

- Location: Backend rate-limiting topology and platform/topology ADR.
- Issue: the current limiter is process-local, so `N` API replicas allow roughly
  `N` times a nominal quota.
- Impact: abuse controls become topology-dependent and can be bypassed across
  replicas.
- Resolution: Beta is constrained to one steady API replica and explicitly gives
  up HA; Production API scale is blocked until a shared gateway/Redis-compatible
  limiter preserves actor/policy/zero-queue semantics.
- Status: resolved as a topology rule; shared limiter remains a Production
  implementation gate.

### High — schema migration could race serving replicas or use excess privilege

- Location: migration architecture and migration/promotion ADR.
- Issue: startup migration or multiple executors would race and make every API
  schema-privileged.
- Impact: partial/locking schema change and unsafe rollout/readiness coupling.
- Resolution: one version-aligned, serialized, least-privilege migration job with
  preconditions, backup/PITR check, verification, and rollout-stop on failure;
  API/worker never migrate.
- Status: resolved architecturally.

### High — cursor key mismatch across replicas could invalidate valid cursors

- Location: cursor HMAC key provisioning and rotation.
- Issue: independent secret updates could make replicas issue and accept different
  keysets.
- Impact: intermittent client failures and unsafe rollback/retirement.
- Resolution: one versioned atomic keyset per environment, readiness/startup
  validation, fingerprint consistency verification, two-phase accepted-set/current
  switch, configurable overlap, and rollback retaining both keys.
- Status: resolved architecturally; provisioning authority and cadence remain
  launch policy.

### Medium — existing health endpoint could be misclassified as readiness

- Location: health/readiness/liveness design.
- Issue: `/api/v1/health` returns process metadata and does not query PostgreSQL.
- Impact: a platform could route traffic to a process unable to serve data, or a
  DB outage could cause harmful liveness restart loops if one probe served both.
- Resolution: retained the endpoint honestly, required dependency-free liveness,
  bounded DB/config readiness, drain state, and separate worker telemetry.
- Status: resolved architecturally; endpoint implementation is a Beta gate.

### Medium — API-hosted workers coupled request scale and background capacity

- Location: service and worker topology.
- Issue: scaling API replicas also scales worker concurrency and DB connections;
  scaling down can interrupt claims.
- Impact: uncontrolled DB load and coupled incident response.
- Resolution: hosted worker accepted only for single-replica Beta; Production uses
  a dedicated bounded multi-replica worker with API worker disabled and current
  lease/outbox semantics unchanged.
- Status: resolved architecturally; dedicated entry point/drain proof is a
  Production gate.

### Medium — local media storage is incompatible with ephemeral immutable containers

- Location: runtime truth, Backend container design, PD-050.
- Issue: `LocalMediaStorage` creates and writes `App_Data/media`.
- Impact: upload loss across replica replacement and inconsistent files across
  scale-out.
- Resolution: prohibited ephemeral Production media; durable object/blob or an
  explicitly managed backed-up persistent store is required before media-enabled
  Beta.
- Status: risk made an explicit Beta architecture gate; provider selection is not
  invented in this docs-only task.

### Medium — backup restore could resurrect deleted identity/private data

- Location: backup/restore and retention/legal-hold boundary.
- Issue: PITR can restore a point before an account/privacy deletion.
- Impact: deleted data could re-enter a serving system.
- Resolution: isolate every restore, restrict access, keep an authoritative
  deletion ledger/workflow, and replay deletion/legal-hold decisions before
  exposure.
- Status: resolved architecturally; restore proof and policy remain launch gates.

### Medium — dead-letter replay lacked a safe authority boundary

- Location: dead-letter ownership/replay.
- Issue: a public or broad replay operation could recreate recipients, duplicate
  effects, or expose payloads.
- Impact: privacy, integrity, and authorization failures.
- Resolution: future internal bounded job/tool only, explicit IDs/cohorts, current
  privacy checks, stable semantic dedupe, dry run, audit, and no public endpoint.
- Status: resolved architecturally; named owner/SLA/tool/runbook remain Beta gates.

### Medium — same-origin API routing had no explicit platform owner

- Location: logical topology, network/TLS/CORS, and frontend immutable strategy.
- Issue: a relative `/api` contract is incomplete unless a concrete trusted
  component owns path precedence, path preservation, certificates, and caching.
- Impact: API traffic could reach Next, lose `/api`, be cached incorrectly, or
  require an unreviewed extra gateway.
- Resolution: selected ACA environment custom-domain rule-based routing with a
  path-separated `/api` rule before the default frontend route, path preservation,
  API cache bypass, and deployment validation. Front Door/WAF is optional only
  after separate threat/cost evidence.
- Status: resolved architecturally.

### Low — Beta API remains a single point of availability

- Location: Beta service/environment topology.
- Issue: one API replica is required to preserve exact process-local rate limits.
- Impact: Beta API interruption during node/process failure outside managed
  restart behavior.
- Resolution: explicitly classified as a Beta availability acceptance, disabled
  scale-to-zero, and made shared limiting a prerequisite for HA scale.
- Status: accepted limitation requiring owner approval; not hidden as HA.

## Threat review after corrections

| Challenge | Result |
|---|---|
| Single points of failure | Beta single API is explicit; Production multi-replica DB/workload design and HA policy gates are stated |
| Secret exposure | Key Vault/Managed Identity, no image/repo/client/log secrets, fail-closed validation |
| Unsafe migrations/races | One serialized version-aligned job; no API startup migration |
| Worker duplicate/loss | Existing lease/ownership/`SKIP LOCKED` semantics preserved; drain/crash/DB failure behavior defined |
| Limiter bypass | Beta replica constraint and Production shared-limiter gate |
| Cursor key mismatch | Atomic shared keyset, two-phase rotation, consistency verification, rollback overlap |
| Frontend config mismatch | Same-origin `/api`, one image, no environment rebuild |
| Ingress ownership/path safety | ACA environment rule-based `/api` route is explicit; order, preservation, cache, TLS, and revision target are tested |
| Backup/privacy conflict | Isolated restore plus deletion-ledger replay before exposure |
| Rollback impossibility | Compatibility matrix, expand/contract, forward-fix, explicit irreversible migration guard |
| Monitoring gaps | Backend/frontend/worker/DB/deletion metrics and owned alert categories defined |
| Ownership gaps | Architecture assigns functional owner boundaries and leaves names/SLA values as explicit launch gates |
| Unnecessary complexity/cost | ACA selected over AKS; Redis/shared limiter and dedicated worker deferred until Production need |

## Final finding classification

| Severity | Unresolved architecture/document blockers |
|---|---:|
| Critical | 0 |
| High | 0 |
| Medium | 0 |
| Low | 0 |
| Informational | 3 |

Informational accepted limitations are: Beta intentionally has one steady API
replica; Azure subscription/region/budget/SLO ownership is not yet approved; and
numeric SLA, retention, legal-hold, RPO/RTO, capacity, and alert values remain
organizational policy rather than invented architecture.

## Gate assessment

Architecture is sufficiently bounded to start separately authorized Deployment A
implementation. It does not authorize Beta or Production launch. The remaining
Beta and Production gates are preserved in the main Deployment Architecture and
must be closed by implemented evidence and owner/policy approvals.

## Validation record

- Documentation-only scope: PASS.
- Markdown path/link and heading-anchor validation: PASS; eight changed/new
  documents, 113 headings, and 28 Markdown links were checked with no missing
  target, missing anchor, duplicate heading anchor, or trailing whitespace.
- Whitespace/diff validation: PASS; tracked diffs pass `git diff --check`, and
  the untracked Markdown files pass the explicit whitespace scan.
- Source/package/project/migration preservation: PASS; all 416 Backend and 166
  Frontend tracked non-document files match their HEAD blobs, all project/package/
  lock/config hashes match the baseline, and the 18-migration aggregate is
  unchanged.
- Runtime health preservation: PASS; the existing Release API, Next frontend,
  and long-lived PostgreSQL container remained healthy without restart.
