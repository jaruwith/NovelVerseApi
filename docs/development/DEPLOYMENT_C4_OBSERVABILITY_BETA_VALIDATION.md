# Deployment C4 Observability and Beta Validation Foundation

Date: 2026-08-09

Decision: implementation-complete locally; cloud plan/apply and deployed-stack
evidence remain pending an approved binding and independent approval.

## Boundary and preservation

The Backend began on `feature/deployment-platform` at
`a76b39d1037821e0c7370f441e8a4e1580c14226`; the Frontend began on the same
branch at `f96a38c78e006b0395d8da0ca92791cf26e78008`. The exact 36-file Backend
and three-file Frontend C1+C2+C3 inventories, hashes, clean indexes, and
`git diff --check` results matched the recorded preservation baseline. No C1,
C2, or C3 evidence was discarded. No schema migration, Azure resource, cloud
identity, secret value, commit, push, merge, or tag was created.

The approved coordinated baseline remains `v1.4.0-alpha.2`. Deployment C4 does
not claim Production readiness and does not introduce a dedicated worker,
distributed limiter, multi-replica API, retention/legal-hold execution, account
deletion orchestration, or a backup restore exercise.

## Inventory and telemetry decision

Before C4, ASP.NET Core already used structured `ILogger` for unhandled failures
and worker-cycle classifications. Health exposed `/api/v1/health/live` and
`/api/v1/health/ready`. Notifications already emitted a portable
`System.Diagnostics.Metrics` meter for processing outcomes, retries, dead
letters, duplicate/suppressed events, materialization and worker latency, rate
limits, cursor failures, privacy rows, pending count, and oldest age. No exporter
subscribed to that meter. There was no browser telemetry SDK, session replay, or
Product analytics collector.

C4 selects the Microsoft Azure Monitor OpenTelemetry distro for ASP.NET Core as
the single application exporter. It supplies ASP.NET Core, HttpClient, logs, and
Application Insights export. The matching Npgsql OpenTelemetry package supplies
PostgreSQL command spans, while the native `Npgsql` meter supplies dependency and
pool metrics. The existing `NovelVerse.Notifications` meter is registered with
the same provider. No second exporter is configured.

The exporter is enabled only by `Observability:Enabled=true` and a runtime
`APPLICATIONINSIGHTS_CONNECTION_STRING`. Beta receives that setting from a
runtime Key Vault reference; no instrumentation key or connection string is in
source, Bicep output, tags, or documentation. Missing exporter configuration
emits a safe warning and does not block liveness or requests. The protected
rollout must nevertheless keep the telemetry gate failed. Export/runtime
network failure remains an asynchronous, non-request-path dependency; absence
of expected telemetry is an operational signal.

Dependency changes are bounded to
`Azure.Monitor.OpenTelemetry.AspNetCore` `1.5.0` and `Npgsql.OpenTelemetry`
`10.0.3`. The exact direct/transitive NuGet vulnerability gate reports zero
affected packages.

## Privacy and cost controls

ASP.NET Core and HttpClient query-string redaction are explicitly enabled at
runtime, and the OpenTelemetry processor independently removes `db.query.text`,
`db.statement`, `http.url`, `url.full`, and `url.query` before export. Npgsql uses the fixed diagnostic pool
name `novelverse-runtime`, rather than its default full-connection-string pool
identity. Unhandled exceptions record only the exception type and endpoint
display name, not the exception payload or raw request path; automatic ASP.NET
exception payload recording is disabled. Metrics use only bounded event type, outcome, policy, attempt
bucket, reason, and operation labels; UUIDs and payload identifiers are absent.

The telemetry contract prohibits Authorization/JWT/cookie values, DB connection
strings, cursor HMAC material, Key Vault values, query values, Comment/Reply
bodies, moderation/report evidence, passwords, and media content. Browser
telemetry, replay, breadcrumbs, and public source-map upload remain disabled.

Beta trace sampling defaults to `0.1` and is constrained to approved values.
Trace-based log sampling is enabled; metrics remain unsampled. Log Analytics
retention remains an explicit parameter and no Production retention is invented.
Default log verbosity is Information with ASP.NET platform noise at Warning.
Query Store SQL text is deliberately not enabled: the Beta example is Burstable,
Microsoft cautions against Query Store on that tier, and query text adds cost and
privacy risk.

## Application Insights, diagnostics, workbook, and alerts

`infra/modules/observability.bicep` defines an environment-scoped,
workspace-based Application Insights component connected to the C1 Log Analytics
workspace. Local authentication is disabled. It also defines a shared Beta
operations workbook for API availability/latency/5xx, PostgreSQL dependency
health, Notifications worker health, migration logs, Frontend health, and ACA
revision state. It is operational telemetry only, not Product analytics.

`infra/modules/platform-diagnostics.bicep` routes selected ACR login/repository
events, PostgreSQL session telemetry/metrics, Key Vault audit events, Azure Files
read/write/delete events, and useful platform metrics. ACA console and system
logs already use the C1 managed-environment Log Analytics binding, so C4 does not
duplicate them through another diagnostic setting.

Ten conditional Beta alert definitions cover API and Frontend unavailability,
sustained readiness failure, elevated 5xx, PostgreSQL connectivity, worker
backlog age, dead-letter presence, migration failure, ACA revision health, and
Azure Files availability. Capacity telemetry remains in the workbook, while
capacity paging awaits an owned threshold instead of alerting on any usage.
Their values are conservative Beta starting defaults, not Production SLOs.
The unavailability queries treat missing replica telemetry as a breach, and the
storage query is scoped to the environment's media account.
`deployAlerts` is false by default and Bicep fails
if it is enabled without an existing approved action-group resource ID. No email,
phone, or owner is invented. A named owner/action group and response path are a
Beta launch gate.

## Corrections made during C4

The independent C4 review found and corrected:

- **High:** Npgsql's default pool metric name can be the connection string. A
  named `NpgsqlDataSource` now prevents credential disclosure.
- **Medium:** the Notifications pending gauge represented only the latest claimed
  batch and always reported oldest age zero. It now measures true pending count,
  oldest age, and current dead-letter count from the outbox.
- **Medium:** unhandled exception logs used raw request paths, allowing identifier
  cardinality and privacy leakage. They now use bounded endpoint names.
- **Medium:** privacy unlink failure had no bounded operational counter. The
  `privacy_failures{operation=unlink_user}` counter now records it without user
  identity.
- **Low:** cumulative C1/C2 regression harnesses still prohibited the C4
  Application Insights resource. They now preserve their original checks while
  recognizing the cumulative C4 output.
- **High:** the first binding draft did not bind every plan/apply-relevant
  network, platform, database, media, and observability parameter. The final
  schema and validator require those values explicitly and the orchestrator
  overrides the example parameter file with the reviewed binding.
- **High:** an ordinary hosted apply runner could not prove access to private
  Key Vault endpoints. Apply is now restricted to the labelled private
  self-hosted Beta runner; plan remains on a hosted runner.
- **Medium:** the initial storage signal would have paged on any capacity use.
  The alert now covers sustained availability only; capacity remains visible in
  the workbook until an owner approves a useful threshold.
- **Low:** actionlint required the custom private-runner label to be declared.
  `.github/actionlint.yaml` now records that intentional runner contract.
- **High:** enabling log export would have transmitted the full exception object
  from the existing unhandled-exception logger. The exported signal is now a
  bounded exception type/endpoint classification and automatic ASP.NET
  exception payload recording is disabled.
- **High:** apply originally re-read environment variables after plan, allowing
  a binding or promoted manifest change between reviewed what-if and apply. The
  plan job now retains its exact non-secret binding, promoted manifest, and
  what-if as one run-scoped artifact; apply downloads that immutable run
  artifact instead of re-reading mutable variables.

A fresh independent cumulative review then found the retained bundle still did
not bind the Bicep source, parameter file, pinned executable, or protected
bootstrap secret, so apply could differ from what-if. It also found that OIDC
tenant/client identity was not cloud-bound, job-wide workflow secret exposure
was broader than necessary, rollback compatibility inputs lacked an approved
hash root, smoke accepted redirect/401 responses as healthy routes, query
redaction relied on an unsafe distro default, and API readiness did not prove
the Azure Files path was mounted. These High/Medium findings were corrected
narrowly: the plan evidence now hashes every input and apply verifies it before
mutation; the binding fixes OIDC identity; secrets are step-scoped; rollback
manifests/config/state are approval-hashed; route checks require exact statuses
and bounded cleanup; redaction is explicit; and readiness verifies the exact
Linux mount plus a bounded write/read/delete probe. CIDR containment/overlap,
existing-certificate-only behavior, exact route-resource inspection, managed
identity/RBAC boundaries, missing-metric alert behavior, and storage alert scope
were also tightened.
The final privacy pass additionally moved the redaction processor ahead of the
Azure exporter registration; OpenTelemetry processor order is significant, so
the prior order could have exported an activity before its tags were removed.
It also disabled EF Core/Npgsql command-category logs and removed PostgreSQL
server-statement diagnostic logs; trace-tag removal alone cannot redact SQL text
that arrives through an independent log pipeline.

Final C4 review has zero open Critical, High, Medium, or Low implementation
findings. Informational cloud evidence remains pending as described below.

## Immutable promotion

`Promote-DeploymentRelease.ps1` validates the approved Deployment B coordinated
manifest, exact API/migration/Frontend archive hashes, full source commits,
GitHub artifact attestations, and the approved Beta ACR binding. Execute mode
requires Docker, authenticated `gh` attestation verification, exact subscription
OIDC context, and explicit plan/apply authorization. It loads the retained image
archives and pushes those exact images without a build. It never selects a
mutable deployment identity.

`New-PromotedReleaseManifest.ps1` emits the coordinated version, commits,
archive/source digests, SBOM/scan hashes, provenance references, target ACR
repositories/resolved digests, timestamp, and run identity. Source and target
digests are separate; `sourceDigestPreserved` is factual. Deployment consumes
only `<acr>/<repository>@sha256:<resolved-digest>`.

## Cloud binding and rollout

`infra/contracts/beta-cloud-binding.schema.json` has no cloud defaults. It
requires the exact subscription, OIDC tenant/client, resource group, region, Beta environment,
ACR/repositories, ACA resources, three workload identities, two Key Vaults and
secret names, PostgreSQL/database and backup/PITR minimum, exact HTTPS hostname,
owned alert action group, approved source/promoted manifest hashes, and separate
plan/apply authorizations.

`Invoke-BetaRollout.ps1` is fail-closed and ordered:

1. validate cloud binding, promoted manifest, and all three ACR digests;
2. resolve Key Vault secret names, bind the three actual managed identities, and
   reject broad or cross-vault roles;
3. verify PostgreSQL Ready state, backup retention, and PITR intent;
4. provision/start the digest-bound manual migration job and wait for terminal
   success (the artifact proves expected DB, advisory lock, exact 18 migrations,
   expected latest migration, and zero pending before exit 0);
5. deploy the digest-bound internal API at Beta `1/1`, with hosted worker,
   secrets, exact durable-media mount, and private DB readiness, and wait for its ready revision;
6. deploy the digest-bound Frontend only after the API gate and wait for health;
7. inspect the actual route resource for `/api` precedence, run smoke and Browser
   E2E, and only then write `HEALTHY` evidence.

Every critical command runs under `ErrorActionPreference=Stop`; no
`continue-on-error` exists. No later stage runs after a failure.

## Deployed smoke, E2E, and rollback

`Test-DeployedBeta.ps1` requires Beta, the exact approved non-Production HTTPS
host, and coordinated release. It validates API live/ready and `/api/v1/...`,
Frontend `/health`, `/`, `/login`, `/notifications`, anonymous Story JSON read,
authentication, broad-CORS rejection, and forwarded-protocol handling. With a
protected synthetic actor it verifies media upload/read/hash/delete through the
supported API and performs best-effort server cleanup even if a later media
assertion fails. It can submit a previous-revision cursor after key overlap. The
rollout also proves API direct ingress is internal.

The Frontend `scripts/test-deployed-beta.mjs` has no local-process or mock path.
It requires a protected Beta actor, exact host/release, and a real synthetic
public Story; it preserves login, same-origin API, Notifications, and no-mock
assertions. It creates no actor. Media smoke owns bounded data cleanup.

`Invoke-BetaRollback.ps1` requires approval hashes for the exact current/previous
promoted manifests, previous config, and compatibility state, plus bound registry/
repository identities, route identities, API/schema/media compatibility,
and retained cursor overlap. It restores exact previous Frontend/API digests and
waits for ready revisions. It has no migration/Down command; DB recovery is
forward-fix only. Local simulation proves
`A_HEALTHY -> B_FAILED -> A_RESTORED`, exact route/artifacts, unchanged media
hash, known config, and no DB downgrade.

## OIDC and plan/apply separation

`.github/workflows/beta-deployment.yml` is `workflow_dispatch` only. Actions are
full-SHA pinned. Permissions default to `contents: read`; only Azure login jobs
receive `id-token: write`. There is no client secret, `pull_request_target`,
untrusted PR cloud access, write scope, or automatic deployment trigger.

The protected `beta-plan` job retains what-if output and hashes the exact cloud
binding, promoted manifest, Deployment IaC/scripts, parameter file, pinned Bicep
binary, and bootstrap secret without retaining the secret value. It cannot apply. The
protected `beta-apply` job is restricted to a labelled private self-hosted runner
that can reach the private Key Vault endpoints. It requires a successful plan,
explicit Apply dispatch, human environment approval, `applyApproved` binding,
and `ConfirmApply`; it rejects any mismatch against the exact run-scoped plan
evidence before mutation. OIDC tenant/client values come from that binding, and
protected values exist only on their exact rollout steps. What-if success never
implies apply. C1/C2 foundation apply,
database-role bootstrap, and private secret population are explicit rollout
preconditions; the application orchestrator does not invent or print their
values.

## Validation evidence

- Bicep `0.46.1` root compile/lint: PASS, no warnings;
- Development/Beta parameter binding: PASS; every apply/rollout gate false;
- cumulative C1+C2+C3+C4 regression: PASS;
- observability, promotion manifest, 14 rollout stages, ten bad-release cases,
  rollback simulation, and deployed E2E config/static tests: PASS;
- actionlint for the SHA-pinned workflow: PASS;
- isolated Release build: PASS, zero warnings/errors;
- directly affected Backend tests: 30/30 PASS;
- post-review exception-privacy focused tests: 18/18 PASS;
- final independent health/configuration/identity/telemetry affected tests after
  the processor/log-path corrections: 31/31 PASS;
- complete Backend test suite after the independent media-readiness test was
  added: 270/270 PASS;
- NuGet vulnerability gate: PASS, zero affected packages;
- migrations: 18; migrations/model snapshot unchanged, so prior drift 0 applies;
- Azure CLI: absent; what-if/apply not run; Azure resources created: zero.

The first normal-output build was blocked by the preserved Development API
holding Release DLLs. A task-owned repository-local output let process tests find
the repository; the clean build and 269 tests passed. That output was removed and
the Development API was not stopped. During the later independent review, a
system-temp full-suite output also produced 267/270 because three process tests
intentionally locate the repository by walking from their output directory;
the repository-local isolated rerun passed 270/270. The fresh migration harness
first exposed that its local non-TLS PostgreSQL fixture was launching the Release
binary as Production after Production TLS enforcement was introduced. The
harness now states its narrower no-startup-migration purpose and launches that
Release binary in Development; separate configuration tests continue to enforce
Production `VerifyFull` and pool-budget requirements. The migration harness then
passed all 18 migrations and failure cases.

## Reviewed Git closure and hosted PR validation

Git closure on 2026-08-09 created Backend PR
[`#12`](https://github.com/jaruwith/NovelVerseApi/pull/12). The reviewed C1-C4
commit was `564a7d0ba70efd8e58aad919353bb5ac12bd2d40`; no merge, tag, release, Azure
login, what-if, apply, ACR promotion, secret population, or Azure resource
creation occurred.

The first hosted run, `31306600824`, is intentionally preserved as a failure:
269/270 tests passed, while the existing
`CommunityPerformanceTests.MillionRowFixtureUsesBoundedIndexedSeeks` one-million-
row fixture exceeded its database read timeout on the GitHub-hosted runner. The
timeout was not suppressed or reported as success. PR correctness CI now
explicitly excludes the existing `Category=Performance` scale gate and verifies
that its classification remains present. Its approved local full-suite evidence
remains 270/270; hosted PR correctness coverage is 268/268.

Two additional hosted portability failures are also preserved. Run
`31307142072` exposed a Windows-only URI assumption in the plan/apply source hash;
the fix uses an OS-aware, root-prefix-validated canonical relative path. Run
`31307296976` then exposed the single-repository checkout's missing sibling
Frontend repository. Coordinated local C4 still validates the Frontend script,
while Backend PR CI reports `SEPARATE_FRONTEND_CI` and the Frontend PR validates
that exact deployed-E2E configuration independently.

Validation-bearing Backend head `97263865dd66c8bf8b9bda55921f3b1e732c8e19`
passed hosted run `31307451278` on GitHub Actions Ubuntu 24.04 in 6m37s:

- official Bicep `0.46.1 (545b338e2c)` with the pinned Linux checksum;
- C1, C2, C3, and C4 compile, Development/Beta parameter, and cumulative
  regression checks;
- actionlint 1.7.7;
- Release build and 268/268 non-performance correctness tests;
- explicit separated performance-gate classification;
- 18 migrations, zero pending model changes, and no startup migration;
- NuGet vulnerability gates, migration artifact/clean-database proof, manifest
  contract tests, and PR whitespace checks.

The hosted C4 result reports `azureCalls: 0`. Azure resources created remain
zero. Cloud what-if, real provider validation, and protected Beta apply remain
future, separately approved gates. **AZURE BETA APPLY NOT AUTHORIZED.**

## Remaining gates

Before Beta apply, a human must approve every cloud-binding field, real artifacts
and attestations, the promoted-manifest hash, private secret provisioning, alert
owner/action group, hostname/TLS, protected OIDC identities/RBAC, budget and
retention, a synthetic test actor, and reviewed what-if. Actual promotion,
migration, deployment, media revision persistence, Key Vault rotation, cursor
overlap, smoke, Browser E2E, and rollback rehearsal remain deployed Beta gates.

Production additionally requires Deployment D: multi-replica API, dedicated
worker, distributed limiter, deletion and retention/legal-hold operations,
SLO/on-call/runbooks, HA/capacity work, restore exercise, Production security/
privacy/cost approval, and Production traffic authorization.
