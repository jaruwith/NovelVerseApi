# NovelVerse Deployment Architecture

| Item | Value |
|---|---|
| Status | Approved architecture; Deployment A+B merged/remote-verified; Deployment C1+C2+C3+C4 foundation implemented and validated locally without Azure apply |
| Scope | Local, Development/Test, Staging/Beta, and Production deployment |
| Coordinated baseline | `v1.4.0-alpha.2` |
| Backend baseline | `a76b39d1037821e0c7370f441e8a4e1580c14226` |
| Frontend baseline | `f96a38c78e006b0395d8da0ca92791cf26e78008` |
| Primary Beta platform | Azure Container Apps with Azure Database for PostgreSQL Flexible Server |
| Production path | Hardened Azure Container Apps; reconsider AKS only when measured requirements justify it |
| Non-claim | This document is not Beta or Production readiness approval |

## Purpose and decision boundary

This document defines the end-to-end deployment architecture for NovelVerse. It
closes architecture choices while preserving policy decisions that require named
product, privacy, safety, legal, security, finance, or operations owners. It does
not claim that pipelines, cloud resources, runbooks, dashboards, or operational
controls exist today. Deployment A+B provide the merged container, health, CI,
migration, and immutable-artifact foundations. Deployment C1 adds locally
validated Azure IaC only; it performs no cloud deployment.

The binding decisions are supplemented by:

- [ADR: deployment platform and topology](adr/ADR_DEPLOYMENT_PLATFORM_AND_TOPOLOGY.md)
- [ADR: migrations, artifacts, and promotion](adr/ADR_DEPLOYMENT_MIGRATIONS_AND_PROMOTION.md)
- [ADR: configuration, security, and operations](adr/ADR_DEPLOYMENT_CONFIGURATION_SECURITY_AND_OPERATIONS.md)
- [Frontend deployment contract](../../../novelverse/docs/architecture/DEPLOYMENT_FRONTEND_CONTRACT.md)

## Current runtime truth

### Backend

- All projects target `net10.0`; the inspected workstation SDK is `10.0.302`.
- Local launch is HTTP `5039`; the Deployment A container listens on internal
  HTTP port `8080`.
- ASP.NET configuration precedence applies: checked-in JSON defaults,
  environment-specific JSON, User Secrets in Development, environment
  variables, and command-line configuration. Production must not use User
  Secrets or checked-in secret values.
- `ConnectionStrings:NovelVerse` is required. The data store and all current
  migrations are PostgreSQL-compatible; PostgreSQL 16 is the approved major.
- EF Core migrations live in `NovelVerse.Infrastructure`; 18 checked-in
  migrations exist at this baseline. The API does not call `Migrate` or
  `EnsureCreated` during startup.
- JWT configuration requires issuer, audience, a signing key of at least 32
  characters, access-token minutes, and refresh-token days. The Development
  placeholder is rejected outside Development.
- `Cors:AllowedOrigins` is an exact list of absolute HTTP(S) origins. Credentials
  are allowed, and the API exposes only the approved response headers.
- Notifications cursor configuration is `CurrentKeyId`, `CurrentKeyBase64`, and
  at most three `PreviousKeys`. Keys are canonical Base64 and at least 32 bytes;
  validation runs at startup.
- The Notifications worker is currently a hosted service in every API process.
  Source bounds are batch 100, concurrency 4, 30-second lease, 10-second renewal,
  eight maximum attempts, and a configured seven-delay retry schedule.
- Notifications rate limits are in-memory and process-local. Defaults are feed
  60/minute, unread 120/minute, mark-one 60/minute, and mark-all 10/minute with
  zero request queue and bounded idle partition eviction.
- `GET /api/v1/health` returns process/service/version/time metadata. It does not
  check PostgreSQL and is not a dependency readiness probe.
- `GET /api/v1/health/live` is dependency-free liveness;
  `GET /api/v1/health/ready` performs bounded PostgreSQL connectivity and, when
  the deployment guard is enabled, exact durable-media mount/write/read/delete
  readiness. It must fail rather than accept an ephemeral path fallback.
  Both are anonymous, minimal, no-store, and excluded from product OpenAPI.
- Media storage is currently `LOCAL` and creates/writes under
  `MediaStorage:LocalRoot` (`App_Data/media` by default). An ephemeral container
  filesystem is therefore not a safe Production media store.
- Application time logic uses UTC/`DateTimeOffset` and PostgreSQL timestamps.
  Hosts, database, logs, and operational tooling must remain UTC/NTP-synchronized;
  local timezone must never define business timestamps.
- No external application service is currently required beyond PostgreSQL and
  the browser-facing frontend. A secret store, registry, monitoring backend,
  durable media store, and optional distributed limiter are deployment
  dependencies introduced by the architecture, not current runtime facts.

### Frontend

- The current runtime is Next.js `16.2.12`, React `19.2.4`, and React DOM
  `19.2.4`. Installed Next declares Node `>=20.9.0`; deployment images must pin a
  supported Node LTS satisfying that constraint.
- Build and serve commands are `npm run build` and `npm run start`. The application
  contains dynamic routes and is deployed as a Node server, not a static export.
- `NEXT_PUBLIC_API_BASE_URL` remains an optional local-development absolute
  origin. With no value, deployed browser requests use relative `/api` paths;
  no environment-specific value enters the container build.
- `next.config.ts` enables standalone output. `.env.local` remains ignored and
  `.env.example` documents local API configuration.
- The active implementation assumes no durable writable filesystem. `.next`
  build output is immutable application content; temporary/cache behavior must
  be directed to allowed ephemeral storage if Next requires it.

## Platform evaluation

| Model | Scaling and worker fit | Operations, health, rollout | Data, secrets, monitoring | Assessment |
|---|---|---|---|---|
| Azure App Service / Web App | Simple API/frontend hosting; background worker and one-shot migration jobs are less explicit | Managed TLS and slots are helpful; coupled web/background lifecycle makes worker isolation awkward | Key Vault references and Application Insights are available | Viable for a small single-replica Beta, but weaker than Container Apps for the planned worker/job topology |
| Azure Container Apps (ACA) | Independent API, frontend, worker, and job units; revision scaling and multiple replicas | Immutable revisions, probes, traffic control, jobs, and graceful revision rollout | Managed Identity, Key Vault, Log Analytics, private networking integrations | **Selected for Beta and initial Production path**; appropriate capability without AKS control-plane burden |
| Kubernetes / AKS | Maximum topology and policy flexibility | Highest operational burden; cluster upgrades, ingress, autoscaling, security, and on-call expertise required | Strong ecosystem but requires deliberate platform ownership | Defer. Adopt only when measured scale, isolation, networking, policy, or multi-service needs exceed ACA |
| VM plus Docker Compose | Low conceptual entry cost; manual scaling and weak workload isolation | Host patching, HA, certs, backups, deploy coordination, and recovery are operator-owned | Secrets/monitoring commonly become bespoke | Local/lab or emergency reference only; not the managed Beta/Production target |

The platform decision is based on current team/product maturity, not theoretical
maximum scale. Budget, subscription, region, formal availability target, and
launch date remain governance decisions.

ACA environment rule-based routing owns the initial same-origin split: the
path-separated `/api` prefix targets the API app without stripping its existing
path, and the default `/` route targets the frontend app. Route order/specificity,
host headers, cache bypass for API traffic, certificate binding, and revision
targets are deployment-tested. Azure Front Door/WAF remains an optional later
edge-hardening decision when global routing, private-origin integration, WAF, or
measured availability/security needs justify its cost; it is not silently assumed.
The reviewed Azure resource surface is the stable environment child resource
`Microsoft.App/managedEnvironments/httpRouteConfigs`. Deployment C1 records the
contract but does not create a route before the C3 target apps, approved domain,
and certificate exist.

## Logical service topology

```text
Internet
  -> ACA environment HTTPS custom domain / rule-based route configuration
      -> Next.js frontend revision
      -> /api reverse route -> ASP.NET API revision(s)
                                -> PostgreSQL 16
                                -> durable media store
                                -> secret store
      dedicated Notifications worker revision (Production path)
        -> same PostgreSQL outbox/inbox schema
      one-shot migration job
        -> same versioned backend artifact and PostgreSQL
```

### Beta topology

- One continuously available frontend revision; minimum one replica.
- One continuously available API replica, with the hosted Notifications worker
  enabled. API scale-to-zero is disabled.
- The single API replica preserves the documented process-local rate limits.
  This is an explicit availability limitation, not an HA claim.
- A rolling revision can briefly overlap old and new replicas. Worker overlap is
  safe because claims use PostgreSQL leases, ownership checks, advisory locking,
  and `SKIP LOCKED`; the ingress must prevent double-serving beyond the intended
  rollout window and the temporary rate-limit multiplication is accepted only
  for deployment overlap.

### Production topology

- Frontend: at least two replicas across platform fault domains where supported.
- API: at least two replicas, with `Notifications:Worker:Enabled=false`.
- Notifications worker: a dedicated workload using the same Release artifact and
  hosted-service entry path, initially two replicas. The extraction must reuse
  the existing outbox, lease, ownership, retry, and materialization semantics; it
  must not redesign delivery contracts.
- A shared limiter at a trusted ingress or a Redis-compatible shared state layer
  is required before horizontally scaled API service. Exact technology is chosen
  during implementation after load/cost validation.
- Migration is a one-shot job and is never run by API or worker replicas.

The current worker is proven multi-process safe: bounded claims use `SKIP LOCKED`,
leases are renewed, recipient-affinity lanes keep one recipient ordered per
batch, and stale ownership cannot finalize. API-hosted worker is acceptable for
Beta. Dedicated Production workers reduce API autoscaling coupling and make
drain, backlog capacity, and failure ownership explicit.

## Environment topology

| Concern | Local | Development/Test | Staging/Beta | Production |
|---|---|---|---|---|
| Frontend | `npm run dev`, one process | One ACA revision, synthetic data | One or more replicas; production-like ingress | Two or more replicas where justified by availability target |
| API | Release/Development local process on 5039 | One ACA API replica | Exactly one steady API replica for process-local limiter | Two or more API replicas after shared limiter exists |
| Worker | Hosted in local API | Hosted in API; evidence hooks disabled | Hosted in the single API replica | Dedicated worker workload, two initial replicas; API worker disabled |
| PostgreSQL | Existing local PostgreSQL 16 container | Isolated managed database/server or isolated DB | Dedicated managed PostgreSQL 16, private access | Dedicated managed PostgreSQL 16 with approved HA |
| Secrets | User Secrets/local environment | Environment-scoped secret store | Key Vault-backed, environment-scoped | Key Vault-backed, least-privilege, audited |
| Migration | Developer command against local DB | Pipeline one-shot job | Approved one-shot job before rollout | Approved serialized job with backup/preconditions |
| Monitoring | Console and local health | Central logs/metrics, basic alerts | Beta dashboards and paging ownership | Production SLO dashboards, alerts, tracing, runbooks |
| Domain/TLS | Local HTTP | Managed non-production hostname/TLS | Managed Beta hostname/TLS | Approved public hostname/TLS |
| CORS | `http://localhost:3000` | Exact Development frontend origin | Exact Beta frontend origin | Exact Production frontend origin |
| Promotion | Local build | Immutable artifact deployed automatically | Same artifact promoted after Development smoke | Same artifact promoted after approval and migration gate |

No real hostname, credential, region, subscription, or policy duration is assigned
by this document.

## Container image architecture

### Backend image

The Deployment A Backend Dockerfile uses pinned .NET 10 SDK and ASP.NET 10
runtime stages. It restores and publishes Release output once, then copies only
published output into the runtime image. Runtime requirements remain:

- run as a numeric non-root user with dropped capabilities;
- expose/listen on the platform-provided internal port (`8080` convention);
- contain no SDK, repository, test assets, User Secrets, credentials, or logs;
- use an immutable root filesystem where framework/temp requirements allow;
- write logs to stdout/stderr and temporary data only to bounded ephemeral paths;
- receive SIGTERM, stop accepting traffic, and allow in-flight requests and the
  worker lease loop to stop within the platform grace period;
- include OCI version/source/revision labels tied to the coordinated release;
- use a probe client supplied by the platform rather than adding a shell solely
  for health checks.

The current local media provider writes to disk. Before Beta media upload is
enabled, implementation must select durable object/blob storage or an explicitly
managed persistent volume with backup semantics. Local media in an ephemeral
container is prohibited.

### Frontend image

Next standalone output is implemented because it preserves the Node server
needed by dynamic routes while reducing the runtime image. Deployment A
validated the current Next 16 convention against the installed documentation.

The image uses dependency, build, and runtime stages; `npm ci` consumes the v3
lockfile; the build runs with a pinned supported Node LTS; only standalone server
output, required static assets, and public assets enter the non-root runtime
image. The image exposes the platform port, writes no persistent application
data, and emits version identity. A small application health route or an
unambiguous static asset is used for the platform probe; a content page is not a
dependency health proxy.

## Configuration and secrets

| Class | Examples | Source and rule |
|---|---|---|
| Public build/runtime configuration | Public API path/origin, deployment version | Same-origin `/api` is preferred; never place a secret in `NEXT_PUBLIC_*` |
| Secret | PostgreSQL credential/connection material, JWT signing material, cursor HMAC keys, future external credentials | Key Vault; workload Managed Identity reads only its environment's named secrets; injected without logging |
| Operational configuration | Worker enabled/batch/concurrency/leases/retry, rate limits, allowed CORS origins, logging levels, request timeouts | Versioned deployment environment variables/config revision; reviewed change record |
| Non-secret platform identity | environment, release/tag, image digest, key IDs | Deployment metadata/environment variables |

Precedence is immutable safe defaults, environment-specific non-secret
configuration, secret references, then narrowly controlled deployment overrides.
Production fails closed on missing/invalid required configuration. Environment
variables are never exported into diagnostics, PR logs, or client bundles.

Managed Identity should authenticate workloads to Key Vault, registry, monitoring,
and supported managed services. PostgreSQL passwordless identity can be evaluated
during implementation; if not supported end-to-end, a rotated least-privilege
database credential remains in Key Vault.

## Cursor HMAC key provisioning and rotation

The platform/security operations owner provisions cursor keys; application
developers do not copy them between replicas. Key IDs are non-secret, bounded
labels such as `notifications-cursor-gNN`; values are random canonical Base64
with at least 32 bytes. Key material and versions are audited in Key Vault.

Every API replica in an environment must receive one identical atomic keyset:
`CurrentKeyId`, `CurrentKeyBase64`, and zero to three `PreviousKeys`. Readiness
fails if the keyset cannot be loaded or startup validation fails. Deployment must
verify the configuration revision/keyset fingerprint (never key bytes) is equal
across replicas.

Rotation is two-phase and rollback-safe:

1. Generate the next version and distribute a keyset that lets all replicas
   accept both old and next keys without exposing either value.
2. Deploy and verify every replica has the accepted set before issuing with the
   next key.
3. Switch the current key ID/value consistently and roll all replicas.
4. Keep the former current key in `PreviousKeys` for the policy-defined cursor
   overlap window.
5. Retire the old key only after the approved window and rollback window have
   elapsed and telemetry shows no unexpected old-key use.

Rollback keeps both versions accepted and selects the current key expected by the
rolled-back image/config. Exact overlap duration and rotation cadence remain
security/product policy; the runbook must name the approver and record Key Vault
versions, configuration revision, deployment, verification, and retirement.

## Rate-limiting topology

The current Notifications limiter and other ASP.NET rate-limit partitions are
per process. With `N` independently serving API replicas, a caller can receive up
to approximately `N` times a nominal quota and partition-memory bounds also
apply per process.

- **Beta:** keep one steady API replica. Process-local limits are accepted only
  with documented reduced availability and brief rollout-overlap multiplication.
- **Production:** a shared limiter is a launch gate before two or more serving
  API replicas. Evaluate Azure gateway/edge limiting for coarse abuse controls
  and a Redis-compatible atomic limiter for JWT actor/policy semantics. Preserve
  zero queue, `Retry-After`, actor isolation, and zero downstream effect on
  rejection.
- Worker throughput and internal migration/ops traffic must not consume public
  client policies. Trusted proxy headers must be accepted only from platform
  proxies; IP-based fallback cannot trust arbitrary client headers.

## PostgreSQL architecture

Azure Database for PostgreSQL Flexible Server compatible with PostgreSQL 16 is
preferred over self-hosting. Required characteristics:

- TLS-required connections and private network reachability from workloads;
- separate least-privilege runtime and migration roles; runtime cannot create or
  alter schema;
- explicit connection budgets across API, worker lanes, migration job, and
  operations, with Npgsql pooling and database maximum-connection headroom;
- automated encrypted backups and point-in-time restore; production HA only
  after region/cost/RTO policy approval;
- maintenance window, version/patch policy, storage auto-growth guardrails,
  slow-query and lock monitoring;
- no read replica until a measured read workload and consistency contract require
  one. Notifications and transactional writes remain on the primary.

## Migration architecture

API startup migration is rejected: concurrent replicas create rollout races,
expand startup blast radius, and conflate readiness with privileged schema
authority. The selected mechanism is a dedicated one-shot migration job built
from the same Backend commit/tag as the API artifact.

The job uses one migration executor, a migration-only database identity, and a
PostgreSQL advisory lock/serialization guard. It checks target database identity,
current migration inventory, expected predecessor, backup/PITR readiness, free
space, and compatibility preconditions; produces no secret-bearing SQL logs;
applies only the reviewed release migrations; verifies model/pending state; and
exits nonzero on any mismatch. Failure blocks application rollout. A documented
operator step is a controlled fallback, not the normal Production mechanism.

The migration artifact must not require the SDK in an API runtime image. It may
be a purpose-built executable/bundle or an isolated job image produced by the
same pipeline. Exact EF mechanism is validated in Deployment B.

### Low-downtime compatibility

Use expand/contract changes:

1. Add backward-compatible schema first (nullable/default-safe columns, new
   tables/indexes using an approved online strategy).
2. Deploy code that can operate with old and expanded schema where the rollout
   window requires it.
3. Backfill in bounded, observable jobs when needed.
4. Switch reads/writes only after all replicas are compatible.
5. Remove old schema in a later coordinated release.

Each change must state old-API/new-DB and new-API/old-DB compatibility. The
frontend and API must tolerate the documented cross-version deployment window.
Destructive type changes, locking rewrites, non-null enforcement without safe
backfill, or event-contract breaks require a maintenance window or multi-release
plan. Irreversible migrations require explicit backup/restore and forward-fix
approval; `Down` is not assumed safe.

## Health, readiness, and liveness

The current `/api/v1/health` is retained as a public-compatible service metadata
check but must not be presented as database readiness.

- `/api/v1/health/live`: unauthenticated, minimal, process/event-loop alive only;
  no PostgreSQL or remote dependency. Temporary DB failure must not restart a
  healthy process repeatedly.
- `/api/v1/health/ready`: startup validates required configuration and the probe
  performs tightly bounded PostgreSQL connectivity plus the required durable
  media mount/write/read/delete check. It returns not-ready
  during graceful drain. Worker health is separate when workers are dedicated.
- Worker health: heartbeat/progress, lease-renewal success, backlog age, and last
  successful batch are metrics; loss of worker readiness must not remove healthy
  API capacity.
- Frontend liveness: minimal Node health route or static asset. Frontend readiness
  confirms the server and immutable assets are available; it does not make every
  probe depend on the API.

No probe returns configuration, connection strings, key IDs beyond approved
deployment metadata, stack traces, or dependency details. Probe timeouts and
failure thresholds are environment policy and must be load-tested before launch.

## Notifications worker operations

Dashboards must include available/claimed/retry/dead-letter counts, oldest
available age, claim and materialization rates, batch latency, lease renewals and
expirations, attempts, suppressions, poison classifications, worker owners, and
last successful cycle. Alerts are based primarily on age and sustained growth,
not a single instantaneous queue count.

During rolling Beta deploy, lease/ownership semantics allow old and new API-hosted
workers to overlap. During Production deploy, stop routing no worker traffic;
mark a worker revision draining, stop new claims, allow bounded lanes to finish,
then terminate within lease/grace limits. A hard crash leaves leases to expire
and another owner reclaims safely. During DB failover workers back off, log only
safe classifications, and recover through leases. During overload, add dedicated
worker replicas within DB connection budget, then investigate producer volume;
never increase unbounded concurrency.

## Dead-letter ownership and replay

The service operations/on-call function owns initial investigation; the owning
product/domain engineer owns event-contract correction; privacy/security/safety
owners join when classification requires it. Names, staffing, numeric SLA, and
alert thresholds remain launch policy and must be filled before Beta.

Any dead-letter presence or sustained growth creates an operational event. Before
replay, capture event type/schema version, safe error code, attempt history,
source existence/current privacy state, recipient eligibility, fix version,
dedupe state, and authorization by the named replay approver. Never copy payload,
JWT, cursor, or key material into tickets/logs.

Replay is a future authenticated internal command/job/tool, never a public HTTP
endpoint. It selects explicit event IDs or a bounded reviewed cohort, preserves
the original semantic dedupe identity, revalidates privacy/recipient rules,
clears terminal state only transactionally, is idempotent, rate/batch bounded,
supports dry-run, and writes an audit record of actor, reason, selection, release,
result, and timestamps without private payload. Unknown/poison events remain
isolated until code/data remediation is approved.

## Account deletion orchestration

A synchronous cross-module/database transaction is not an acceptable Production
orchestrator: it would hold broad locks, couples future services, and cannot
recover safely from external failures. Use one authoritative, durable,
idempotent workflow owned by the account/privacy service boundary:

1. Persist a deletion operation ID and make the account mutation-ineligible.
2. Revoke refresh/access sessions and block new authorization.
3. Invoke Identity, authored/public content policy handling, Community,
   Social/Engagement, Notifications unlink, media ownership, and any future
   external processors using idempotent operation ID steps.
4. Preserve restricted moderation/legal evidence only according to approved
   policy and legal hold; remove or neutralize public identity relationships.
5. Verify every participant and absence of addressable Notifications/outbox
   resurrection; record privacy-safe completion evidence.
6. Retry failed steps with bounded backoff; expose partial state to operators;
   require explicit recovery/escalation rather than silently declaring success.

The workflow may begin as a durable database-backed state machine/job before a
separate orchestrator product is justified. Ownership, user communication,
completion deadline, and legal bases are Beta/Production policy gates.

## Retention and legal hold boundary

| Data category | Architectural handling | Policy still required |
|---|---|---|
| Public content | Domain deletion/tombstone rules; unlink public identity as approved | Retention, recovery, copyright/legal obligations |
| Account identity and sessions | Authoritative deletion workflow; credentials/sessions revoked | Recovery window and statutory/audit requirements |
| Notifications inbox | Recipient unlink removes addressed rows; actor unlink neutralizes actor identity | Inbox retention/expiry clock |
| Processed outbox | Operational/idempotency record; no public body/private evidence | Retention clock and minimum dedupe history |
| Dead letters | Restricted operational record, bounded access | Investigation/replay retention and owner/SLA |
| Moderation evidence/audits | Restricted safety data; never exposed through Notifications | Retention clock, legal-hold authority/release, audit expiry |
| Logs/metrics/traces | Privacy-minimized, access-controlled telemetry | Retention and deletion/anonymization policy |
| Backups | Encrypted recovery copies with restricted restore | Backup retention, legal hold, post-restore deletion replay |

Legal hold is a policy-controlled intercept in the authoritative deletion/expiry
workflow for eligible restricted records. It does not silently preserve public
visibility or restore identities. No duration, hold authority, release process,
or jurisdiction is invented here.

## Backup and restore

Managed encrypted automated backups and PITR are required for Staging/Beta and
Production, with least-privilege access, separate recovery authorization, backup
failure alerts, and provider redundancy matching approved RPO/RTO. RPO, RTO,
retention, geography, and HA values remain operational/legal decisions.

Restore tests run on a schedule and before material migration risk: restore into
an isolated private environment, deny public outbound/ingress, use authorized
operators, verify integrity and migration inventory, run safe smoke checks, and
destroy the isolated copy according to policy. A restored older backup can
contain data already deleted from primary; the recovery runbook must replay the
authoritative deletion ledger/legal-hold decisions before service is exposed.

## Capacity and fillfactor

Notifications inbox uses `fillfactor=50` to preserve page room for read-state
updates. This deliberately amplifies table/index storage and must not be changed
without measured plans. Monitor table/index bytes, live/dead tuples, page density,
HOT update ratio, autovacuum lag/count/duration, bloat estimates, read/write
latency, buffer/cache behavior, and storage growth.

Also monitor inbox rows per active user and age distribution; available/claimed,
processed, retry, and dead-letter outbox accumulation; index size/selectivity;
WAL generation; connection/lock pressure; disk IOPS/throughput; free space and
forecasted exhaustion. Retention policy and measured vacuum behavior determine
capacity, not an assumed row lifetime. Production requires a reviewed forecast,
autovacuum/storage plan, and alert thresholds.

## Observability and privacy-safe telemetry

Azure Monitor/Application Insights with OpenTelemetry-compatible instrumentation
is the preferred direction, while keeping application instrumentation portable.
Correlate deployment version, environment, trace/request ID, operation class, and
safe outcome codes.

Backend signals include request rate/latency/status, timeouts, 5xx, PostgreSQL
dependency latency/failure, pool use/wait/exhaustion, locks/slow queries, worker
queue and lease metrics, retries/dead letters, mark-all latency, rate-limit
accept/reject/capacity, migration execution, account-deletion step failure, and
health state. Frontend signals include release/version, server availability,
Node errors, client error cohorts, API failure classes, route latency, and
optional privacy-reviewed Web Vitals.

Telemetry must not contain UserId or stable identity unless separately approved,
JWT/refresh tokens/cookies, cursor strings, HMAC/JWT/DB secrets, request/Comment/
Reply bodies, notification payload/message snapshots, report evidence, moderator
notes, or raw query strings with private data. Sampling and diagnostic escalation
must preserve these rules.

## Alerting model

Beta needs owned alerts for frontend/API availability, sustained 5xx, PostgreSQL
connectivity, migration failure, worker backlog age, dead-letter presence/growth,
backup failure, storage pressure, and connection exhaustion. Production adds
SLO/error-budget alerting, regional/replica health, sustained latency, CPU/memory,
autoscaling saturation, key/secret expiry, restore-test failure, deletion workflow
stalls, capacity forecast, and security/anomaly signals.

Thresholds and numeric response times are set from baseline measurements and
approved SLO/SLA policy. Each alert must name severity, owner, route, dashboard,
runbook, deduplication/suppression, and resolution evidence; pages must be
actionable rather than generated from every transient metric.

## CI architecture

| Cadence | Backend | Frontend | Cross-stack/evidence |
|---|---|---|---|
| Pull request | Restore, Release build, complete tests, migration/model drift, direct/transitive vulnerability scan, format/diff check | `npm ci`, tests, lint, typecheck, production build, full and production audit, diff check | Deterministic smoke where practical; changed-risk checks |
| Main | Repeat PR gates from clean checkout; build/sign/scan candidate images | Repeat PR gates; build/sign/scan standalone image | Clean-database migration and real-stack smoke |
| Release candidate | Artifact provenance/SBOM, clean DB, restore/migration rehearsal | Immutable artifact verification | Complete Browser E2E, process/crash proof when worker semantics changed, affected scale proofs |
| Scheduled/manual | Dependency/image scans, restore test, selected performance regression | Dependency/image scans, browser matrix as approved | Million-row/scale, failover/process evidence, disaster recovery exercises |

Expensive tests are not dropped: they move to the cadence where their cost and
environment realism are meaningful. A semantic change to worker/process, schema,
cursor, privacy, rate limit, or performance path triggers its focused evidence in
the PR or release candidate regardless of schedule.

## CD and immutable promotion

```text
reviewed commit / coordinated SemVer tag
  -> build Backend, worker/migration, and Frontend immutable artifacts once
  -> unit/integration tests, SBOM, dependency and image scan, sign/provenance
  -> deploy exact digests to Development
  -> migrate Development, smoke, real-stack checks
  -> promote the same digests to Staging/Beta
  -> approval and production preconditions
  -> backup/PITR check and serialized Production migration job
  -> deploy Production revisions with controlled traffic
  -> post-deploy health, smoke, metrics, and audit evidence
```

Artifacts are identified by coordinated SemVer, repository commit, and immutable
digest. Environment configuration and secret references vary; source and image
contents do not. Backend and frontend may have different image digests but share
the coordinated release version. No environment rebuild is allowed.

## Rollback

- Frontend: shift traffic to the prior signed immutable image/config revision.
- Backend: shift to the prior image only when the current database schema remains
  backward-compatible; otherwise forward-fix or use the rehearsed maintenance
  procedure.
- Database: forward-fix is preferred. `Down` runs only when reviewed, data-safe,
  and rehearsed. Restore is a disaster-recovery operation, not a routine code
  rollback.
- Worker: the previous worker must understand currently stored event/schema
  versions and current outbox columns. If not, pause claims and forward-fix; do
  not run an incompatible binary.
- Cursor rotation: rollback keeps both key versions accepted and restores the
  previous issuing key/config without deleting the next secret.

Every deploy records a rollback decision point, compatibility matrix, operator,
artifact digests, database migration state, and validation result.

## Network, TLS, proxy, and CORS

- HTTPS-only public ingress with managed certificates and HTTP-to-HTTPS redirect.
- Public frontend ingress; API reachable through the same public edge under
  `/api` using ACA environment rule-based routing, and optionally a private
  service name for internal jobs. The path-separated `/api` rule is evaluated
  before the default frontend route and preserves `/api/v1/...` at the origin.
- PostgreSQL, Key Vault private endpoint/access, and worker/migration traffic are
  non-public. Egress is minimized and audited.
- CORS contains exact environment frontend origins only; no wildcard with
  credentials. Same-origin routing reduces CORS exposure but the API policy
  remains explicit for supported direct clients.
- ASP.NET must process forwarded scheme/host/client information only from trusted
  platform proxies. Proxy configuration must preserve HTTPS links and prevent
  spoofed source identity used by fallback rate partitions.
- Security headers include HSTS at the trusted edge/application as appropriate,
  CSP designed for Next assets, `nosniff`, referrer policy, and frame policy.

## Frontend environment strategy

`NEXT_PUBLIC_*` values are build-time embedded, so one image per environment
would violate immutable promotion. The selected design is a same-origin API path:
browser clients use relative `/api/v1/...`; the platform edge routes `/api` to the
Backend. This lets one frontend image move unchanged from Development to
Production and avoids CORS for normal browser traffic.

Local Development retains the explicit absolute API base through `.env.local`.
If a separate API origin becomes mandatory, a small allow-listed runtime config
document loaded before application initialization may be designed later; it must
contain public values only, be schema-validated, use CSP, and fail closed. Per-
environment image rebuild is rejected.

## Security hardening gates

Beta requires non-root/minimal pinned images, no embedded secrets/source, signed
or provenance-attested artifacts, dependency/image scans, exact TLS/CORS, Key
Vault/Managed Identity, least-privilege database identities, Production error
handling, no Development/Scalar/test/evidence hooks, durable media decision,
privacy-safe logs, restore access control, and environment isolation.

Production additionally requires read-only roots where validated, dropped Linux
capabilities, registry pull/deploy role separation, private service dependencies,
approved source-map policy (private upload or disabled public maps), WAF/edge
abuse decision, shared limiter, HA/capacity review, incident access auditing,
secret/key rotation proof, backup restore proof, and complete runbooks.

`ASPNETCORE_ENVIRONMENT` must be `Development` only in local/Development. Staging
and Production use non-Development behavior; no public OpenAPI/Scalar or dev/test
endpoint is enabled. Containers and logs never print environment variables.

## Environment data policy

- Local/Development use synthetic or purpose-created non-sensitive accounts and
  content. Developer machines do not receive Production exports by default.
- Staging uses synthetic production-shape fixtures. A Production-derived copy is
  exceptional: it requires approval, irreversible masking/tokenization before
  broader access, isolated transport/storage, restricted access, and deletion
  evidence. Raw credentials, tokens, reports, moderator notes, and identities are
  never copied for E2E.
- Production is authoritative. Tests use dedicated controlled accounts and
  bounded cleanup; destructive/process evidence and load fixtures run outside
  Production.

## Required runbooks

Implementation cannot claim environment readiness until the applicable runbooks
exist and are exercised:

1. deploy and post-deploy validation;
2. application rollback and traffic recovery;
3. migration precheck, failure, partial completion, and forward-fix;
4. PostgreSQL outage/failover and connection exhaustion;
5. worker backlog, lease failure, overload, and safe drain;
6. dead-letter investigation and bounded audited replay;
7. cursor HMAC key provisioning, rotation, rollback, and retirement;
8. JWT/database/external secret rotation;
9. account deletion partial failure and completion verification;
10. backup failure, isolated restore, and deletion-ledger replay;
11. high error/latency and frontend availability;
12. storage/capacity/autovacuum exhaustion;
13. security incident access/key containment.

Commands, thresholds, owners, escalation contacts, and approvals are added only
when implementation and organizational ownership exist.

## Implementation packages

### Deployment A — container and health foundation

- **Implemented and locally validated.** See
  `docs/development/DEPLOYMENT_A_CONTAINER_HEALTH_FOUNDATION.md` and the paired
  Frontend evidence document.
- Backend and standalone Frontend multi-stage images, non-root hardening, local
  container validation, durable media decision.
- Separate liveness/readiness endpoints and graceful drain behavior.
- Same-origin client boundary, configuration validation, and repository
  dependency vulnerability scans.

### Deployment B — CI, migration, and immutable artifacts

- **Implemented, independently approved, merged, and verified on GitHub-hosted
  CI.** See
  `docs/development/DEPLOYMENT_B_CI_MIGRATION_ARTIFACTS.md` and the paired
  Frontend evidence document.
- Secretless read-only PR CI plus trusted main/tag artifact workflows; full-SHA
  action pins and least workflow permissions.
- Commit-SHA-tagged Backend, Frontend, and migration images whose manifest
  digests, exact archives, SPDX SBOMs, High/Critical Trivy scan reports, and
  GitHub artifact provenance are retained together.
- A purpose-built .NET migration executable/job image with PostgreSQL advisory
  serialization, explicit database/inventory preconditions, clean-database,
  concurrent-executor, already-current, and failure proofs.
- Machine-readable component/coordinated manifests and immutable same-digest
  promotion validation. Registry publication and cloud deployment remain
  Deployment C.

### Deployment C — Development and Beta platform

- **C1 implemented and locally validated:** resource-group-scoped Bicep defines
  Standard ACR, the VNet/subnet foundation, an external workload-profile ACA
  environment, and its Log Analytics dependency. It creates no app, database,
  identity, domain, certificate, or Azure resource during local validation. See
  `docs/development/DEPLOYMENT_C1_AZURE_IAC_FOUNDATION.md`.
- **C2 implemented and locally validated:** private PostgreSQL Flexible Server
  16/private DNS, separated database roles, private RBAC Key Vaults, user-assigned
  identities, secret/rotation contracts, and a disabled-by-default manual ACA
  migration job. No cloud apply or secret population occurred. See
  `docs/development/DEPLOYMENT_C2_IDENTITY_DATABASE_MIGRATION.md`.
- C3: **implemented locally without Azure apply** — digest-bound API/frontend
  apps, native same-origin route, optional domain/certificate binding, HTTPS,
  narrow forwarded-header/CORS handling, private durable media, and enforced
  single-API hosted-worker Beta topology. Deployed-stack validation remains C4.
- C4: **implemented and locally validated without Azure apply** â€” one Azure
  Monitor OpenTelemetry exporter, workspace-based Application Insights, bounded
  diagnostics, Beta workbook/owned alerts, exact ACR promotion manifest/tooling,
  fail-closed plan/apply rollout, deployed smoke/Browser E2E foundations, and an
  executable forward-fix-only rollback contract. Cloud what-if, deployment, and
  deployed-stack evidence await an approved binding. See
  `docs/development/DEPLOYMENT_C4_OBSERVABILITY_BETA_VALIDATION.md`.

### Deployment D — Production operational closure

- Dedicated worker workload, distributed limiter, HA/capacity/autovacuum review,
  account-deletion orchestration, retention/legal-hold decisions.
- Backup/PITR restore proof, complete runbooks, rollback rehearsal, Production
  security/observability review, and final deployment validation.

Packages require separate implementation review and authorization. Architecture
completion does not waive their Beta/Production gates.

## Gate classification

### Architecture decisions closed

- ACA and managed PostgreSQL selected; AKS deferred behind evidence.
- Beta single-API/hosted-worker and Production scaled-API/dedicated-worker paths.
- Immutable images and same-origin frontend API promotion.
- One-shot serialized migrations; no API startup migration.
- Shared cursor-key rotation sequence and all-replica consistency rule.
- Beta limiter constraint and Production shared-limiter gate.
- Account-deletion orchestration direction, dead-letter replay boundary,
  observability categories, backup/restore process, and runbook inventory.

### Remaining Beta gates

- Cloud subscription/region/budget and named platform/security/operations owners.
- Implemented/scanned containers, liveness/readiness, durable media storage, CI/CD,
  migration job, Development/Beta resources, TLS/domain and exact origins.
- Key Vault identities and exercised cursor/JWT/DB secret rotation.
- Single-replica availability acceptance; dead-letter owner, response policy, and
  replay procedure; Beta dashboards/alerts and account-deletion owner/workflow.
- Approved Beta data, retention/legal-hold handling, backup/PITR configuration,
  restore exercise, capacity thresholds, and runbooks.

### Remaining Production gates

- Approved SLO/SLA, RPO/RTO, retention/legal-hold and backup geography/duration.
- Shared limiter; dedicated worker deployment and drain/failover proof.
- Multi-replica/HA, DB connection and capacity/fillfactor/autovacuum evidence.
- Complete deletion orchestration, restricted evidence policy, audited replay,
  observability/on-call ownership, disaster recovery and rollback exercises.
- Production threat/security review, cost approval, launch approval, and every
  required operational runbook tested.

## Platform references reviewed

- [Azure Container Apps revisions and readiness-controlled rollout](https://learn.microsoft.com/en-us/azure/container-apps/revisions)
- [Azure Container Apps custom-domain rule-based routing](https://learn.microsoft.com/en-us/azure/container-apps/rule-based-routing-custom-domain)
- [Azure Container Apps health probes](https://learn.microsoft.com/en-us/azure/container-apps/health-probes)
- [Azure Container Apps jobs](https://learn.microsoft.com/en-us/azure/container-apps/jobs-get-started-cli)
- [Azure Container Apps Key Vault secret references](https://learn.microsoft.com/en-us/azure/container-apps/manage-secrets)
- [Azure Database for PostgreSQL private networking](https://learn.microsoft.com/en-us/azure/postgresql/flexible-server/concepts-networking-private)
- [Azure Database for PostgreSQL backup and point-in-time restore](https://learn.microsoft.com/en-us/azure/postgresql/backup-restore/concepts-backup-restore)
- [Azure Database for PostgreSQL high availability](https://learn.microsoft.com/en-us/azure/postgresql/flexible-server/concepts-high-availability)

These references establish available platform mechanisms, not configured NovelVerse
resources. Provider defaults and limits must be rechecked during implementation.
