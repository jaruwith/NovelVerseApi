# Deployment C Independent Final Review

Date: 2026-08-09

Decision: Deployment C1+C2+C3+C4 is approved for reviewed local commits. This
is not a Beta deployment, Production approval, or Azure apply authorization.

## Baseline and reviewed scope

The review began on `feature/deployment-platform` at Backend
`a76b39d1037821e0c7370f441e8a4e1580c14226` and Frontend
`f96a38c78e006b0395d8da0ca92791cf26e78008`, both at upstream ahead/behind
`0/0`, with clean indexes and `git diff --check` passing. The initial Backend
inventory was exactly 58 files (14 tracked modifications, 44 untracked) with
aggregate path/classification/content SHA-256
`0e6f8b67e94e141be561a89970b7a189a3511725517bd181e7097dde1f6a08d9`.
The Frontend was exactly five files (two tracked modifications, three untracked)
with aggregate SHA-256
`387712044ae5176c94a81defab167ea8bde1eb180e5023a5ee24012b1abb5aaa`.
No unrelated path was present.

The complete path classification is:

- application/source/config/dependency (12):
  `NovelVerse.Api/Extensions/ServiceCollectionExtensions.cs`,
  `NovelVerse.Api/Health/DeploymentHealthChecks.cs`,
  `NovelVerse.Api/Middleware/ApiExceptionHandler.cs`,
  `NovelVerse.Api/Observability/DeploymentObservabilityExtensions.cs`,
  `NovelVerse.Api/NovelVerse.Api.csproj`, `NovelVerse.Api/Program.cs`,
  `NovelVerse.Api/appsettings.json`,
  `NovelVerse.Application/Features/Notifications/NotificationContracts.cs`,
  `NovelVerse.Infrastructure/DependencyInjection.cs`,
  `NovelVerse.Infrastructure/Notifications/NotificationTelemetry.cs`,
  `NovelVerse.Infrastructure/Notifications/NotificationWorker.cs`, and
  `NovelVerse.Infrastructure/Persistence/SocialPrivacyService.cs`;
- tests (four): `NovelVerse.Api.Tests/DeploymentHealthEndpointTests.cs`,
  `NovelVerse.Api.Tests/DeploymentConfigurationValidationTests.cs`,
  `NovelVerse.Api.Tests/Identity/IdentityFoundationTests.cs`, and
  `NovelVerse.Api.Tests/Media/DeploymentMediaPersistenceTests.cs`;
- workflow (two): `.github/actionlint.yaml` and
  `.github/workflows/beta-deployment.yml`;
- IaC/contracts (23): every file under `infra/`—`README.md`,
  `bicepconfig.json`, two JSON contracts, `database/bootstrap-roles.psql`, two
  environment parameter files, `main.bicep`, and the 15 files under
  `infra/modules/`;
- executable validation/promotion/rollout scripts (13):
  `scripts/DeploymentC4.Common.ps1`, `scripts/Invoke-BetaRollback.ps1`,
  `scripts/Invoke-BetaRollout.ps1`, `scripts/New-PromotedReleaseManifest.ps1`,
  `scripts/Promote-DeploymentRelease.ps1`, `scripts/Test-DeployedBeta.ps1`,
  `scripts/deployment-c3-local-router.mjs`,
  `scripts/test-deployment-b-migrations.ps1`, and the five
  `scripts/test-deployment-c*.ps1` C1/C2/C3/C3-topology/C4 harnesses;
- shared architecture/evidence (eight):
  `docs/architecture/DEPLOYMENT_ARCHITECTURE.md`, the two Deployment ADRs,
  `docs/development/DEPLOYMENT_C1_AZURE_IAC_FOUNDATION.md` through C4, and this
  independent review.

The five Frontend paths are deployment-only: shared roadmap/contract documents
`docs/08_ROADMAP.md` and
`docs/architecture/DEPLOYMENT_FRONTEND_CONTRACT.md`; C3/C4 evidence
`docs/development/DEPLOYMENT_C3_FRONTEND_APPLICATION_PLATFORM.md` and
`docs/development/DEPLOYMENT_C4_FRONTEND_BETA_VALIDATION.md`; and deployed-test
script `scripts/test-deployed-beta.mjs`.

The review independently read the Deployment architecture/ADRs, all C1-C4
evidence, actual Bicep modules and compiled ARM, Deployment B artifact chain,
promotion/rollout/rollback scripts, both deployed-test runners, GitHub workflows,
application configuration/telemetry/health code, Notifications worker metrics,
database bootstrap/migration executable, and critical tests. Earlier C3 Docker
replacement evidence was reused only after confirming that the Dockerfile,
`LocalMediaStorage`, media endpoints, and provider semantics had not changed.
Fresh Docker Engine access and the preserved `novelverse-postgres` service were
also verified.

## Independent architecture and security result

The cumulative architecture is coherent: authenticated ACR promotion feeds
digest-only ACA job/apps; C1 networking connects ACA to private PostgreSQL, Key
Vault endpoints, and Azure Files; distinct user-assigned identities receive only
ACR Pull plus their own vault's Secrets User role; migration is a serialized,
manual, digest-bound job; the API remains internal at Beta 1/1 with the hosted
worker; the public Frontend and environment HTTP route preserve `/api` before
the catch-all; Azure Files is the only Beta media persistence; and workspace-
based Application Insights, bounded diagnostics, workbook, and alerts share the
C1 Log Analytics workspace.

The compiled graph contains 65 expanded resources/deployments, including two
Container Apps, one manual Job, one ACA environment and route config, three
workload identities, five narrow role assignments, PostgreSQL 16, two private
Key Vaults, three private endpoints/DNS zone groups, private Azure Files, one
Application Insights component/workbook, ten loop-expanded alert rules, and six
diagnostic settings. No Redis, App Service, VM, SQL Database, Kubernetes,
Production environment, separate worker, or C4-external resource family exists.

PostgreSQL public access is disabled, TLS is required, runtime/migration roles
are separate non-administrative principals, runtime pool budget is enforced,
the migration binary checks expected database/history/latest migration/zero
pending under an advisory lock, and API startup contains no migration command.
Key Vault and media storage use public-network deny plus private endpoints. API
ingress is internal, Frontend ingress is HTTPS-only, CORS is absent in Beta, and
only platform-owned forwarded-proto handling is enabled. Exact private DNS,
route-provider, certificate, mount, and forwarded-header behavior remain Azure
validation gates rather than local claims.

Telemetry uses one Azure Monitor OpenTelemetry distro/exporter plus Npgsql
instrumentation. Query redaction is explicit for ASP.NET Core and HttpClient;
an activity processor removes URL/query and SQL-statement tags; exception
logging is bounded; no body/header/cookie/token/media content is collected by
custom code; sampling is 0.1 by Beta default; dimensions are bounded; exporter
loss is not a request-path dependency. Alerts are conditional on an owned action
group, use Beta operational defaults rather than SLOs, treat missing replica
telemetry as unavailable, and scope storage signals to the media account.

## Findings and corrections

No finding was accepted merely because earlier evidence reported PASS.

- Critical: zero.
- High, corrected: apply did not consume a complete immutable what-if input
  identity; OIDC tenant/client was mutable; workflow secrets were job-wide.
  Plan evidence now hashes the exact binding, promoted manifest, Deployment
  source, parameter file, pinned Bicep binary, and bootstrap secret, and apply
  rejects any mismatch before mutation. OIDC client/tenant/principal are
  cloud-bound and broad/secret-reading deployment roles are rejected. Secrets
  are scoped to the exact plan/apply steps.
- High, corrected: rollback trusted caller-supplied compatibility state and
  could name an artifact outside the binding. Current/previous manifests,
  previous config, and rollback state now require approved hashes, exact ACR/
  repository identity, and exact prior digests. No `Down` path exists.
- High, corrected: deployed smoke accepted redirects or 401 as healthy for
  health/content routes. Each route now has an exact expected status, the Story
  response shape and exact HTTPS origin are checked, and media has best-effort
  cleanup after partial failure.
- High, corrected: API readiness could pass when the configured media path was
  merely an ephemeral directory. Deployment enables a Linux mount check plus a
  bounded write/read/delete probe on the exact media root; no mount means 503
  before ACA traffic advance.
- Medium, corrected: Azure Monitor distro query redaction was not explicit;
  automatic-certificate intent had no implementing resource; CIDRs were only
  regex-checked; unavailable alerts could miss total metric absence; Key Vault
  validation used secret-get rather than metadata-list permission. These are
  now explicit redaction, existing-certificate-only, parsed/contained/non-
  overlapping CIDRs, missing-data alerts, and metadata-only secret checks.
- High, corrected during the final privacy pass: the redaction processor was
  registered after Azure exporter setup even though OpenTelemetry processors run
  in registration order. Redaction/Npgsql tracing are now registered before the
  exporter, and the regression asserts that order.
- High, corrected during the final log-path pass: EF Core command logs and
  PostgreSQL server diagnostic logs could bypass trace redaction and export SQL
  text. Command categories are disabled and the statement-bearing PostgreSQL
  log category is omitted; sessions, metrics, and redacted dependency spans
  retain the Beta operational signal.
- Medium, corrected: promotion compared BuildKit's possibly-manifest digest to
  Docker's config ID. It now re-hashes the attested archive immediately before
  load and verifies the immutable loaded ID and revision label, while binding
  source and resulting ACR digests separately and factually.
- Low, corrected: the standalone migration harness launched a local non-TLS
  fixture as Production after Production TLS validation was added. It now tests
  the Release binary's no-startup-migration behavior in Development; dedicated
  configuration tests retain the Production TLS/pool proof.
- Informational, open by design: several cumulative regression tests include
  source/static assertions and cannot prove Azure provider behavior. This review
  additionally traversed actual compiled ARM and records all provider-only gates
  below. The bad-release matrix and rollback transition tests are local models,
  not claims of a deployed rollback.

After corrections there are zero open Critical, High, Medium, or Low Deployment
C implementation blockers.

## Fresh validation

- Official cached Bicep CLI `0.46.1 (545b338e2c)`, Windows asset SHA-256
  `441d3d6094513acaa8a9be0b96b754d174bc0c19064c7be04e35b87e67b66250`:
  root compile/lint PASS with no warnings; Development and Beta binding PASS;
  C1, C2, C3, and C4 cumulative regressions PASS.
- Isolated Release API build: PASS, zero warnings/errors. The normal output was
  initially locked by the preserved long-lived Development API, which was not
  stopped.
- Initial focused health/configuration tests: 18/18 PASS; final affected
  health/configuration/identity/telemetry pass after all privacy corrections:
  31/31 PASS.
- First system-temp full-suite run: 267/270 with three repository-locator fixture
  failures; repository-local isolated rerun: 270/270 PASS, zero skipped.
- Migration harness: initial local TLS/environment mismatch preserved above;
  corrected rerun PASS with 18 migrations, concurrency/already-current/error/
  lock proofs, and no startup migration. EF pending-model check: zero drift.
- Frontend: 272 Vitest plus four Node evidence tests = 276 PASS; lint, typecheck,
  and Next 16.2.12 production build PASS.
- actionlint 1.7.7: every Backend and Frontend workflow PASS. Beta workflow is
  dispatch-only, SHA-pinned, OIDC-only, protected by separate plan/apply
  environments, and has no PR cloud path or automatic apply.
- Vulnerabilities: zero NuGet findings; npm full and production-only audits both
  report zero. `Azure.Monitor.OpenTelemetry.AspNetCore` 1.5.0 is Microsoft/MIT;
  `Npgsql.OpenTelemetry` 10.0.3 is Npgsql/PostgreSQL-license; both are compatible
  with net10.0 and resolve expected OpenTelemetry 1.15.x dependencies.
- Dirty-scope secret/artifact scan: zero genuine secrets, cloud credentials,
  private keys, generated ARM, state, or deployment output. Synthetic test GUIDs,
  documented built-in role IDs, and explicit CI-only fixtures were reviewed.
- Final `git diff --check`: PASS; indexes remain empty; no Azure CLI/auth was
  present; Azure validate/what-if/apply calls and resources created remain zero.

## Required human binding and cloud gates

Before what-if: approve the subscription, existing resource group, region and
suffix/naming, non-overlapping CIDRs, ACR/ACA/Key Vault/PostgreSQL/media names,
SKUs/storage/backup/retention, hostname plus existing certificate (if custom),
action group/owner, OIDC client/tenant/principal and least-privilege custom role,
private runner/network path, PostgreSQL bootstrap secret, exact source/promoted
manifests and digests, and plan authorization. C1/C2 foundation creation,
database-role bootstrap, private runtime/migration secret population, synthetic
Beta actor/Story fixture, and actual ACR promotion are explicit prerequisites to
application rollout.

Before protected apply: retain and review the exact what-if bundle, approve any
create/modify/delete/replacement effects, set apply authorization and GitHub
environment approval, preserve the same bound bootstrap secret, and prove the
private runner reaches the environment.

Azure-only Beta gates are provider registration/API support; subnet delegation
and private DNS resolution; ACR push/pull and source-to-target digest binding;
PostgreSQL private TLS/Ready/backup/PITR behavior; Key Vault managed-identity
resolution and rotation; Azure Files private mount/revision persistence/delete;
ACA job exit and migration inventory; revision readiness/overlap and worker
leases; actual HTTP-route precedence/custom certificate/HTTPS/forwarded-header
behavior; diagnostic categories/KQL ingestion/alert action delivery; deployed
smoke, Browser E2E, cursor overlap, media restart persistence, and rollback
rehearsal. What-if is pending because no approved binding or Azure CLI/auth is
present. Apply is separately unauthorized.

## Deployment D / Production boundary

Deployment C does not claim multi-replica Production API, distributed limiting,
a dedicated worker, Production retention/legal hold or account-deletion
orchestration, HA/capacity finalization, restore exercise, SLO/on-call readiness,
Production smoke/traffic, or launch approval. Those remain Deployment D and
Production gates.

## Approval

The exact local Deployment C implementation is coherent and has no open local
commit blocker. It may proceed to reviewed local commits. A later real Beta
binding may proceed to separately reviewed cloud validation/what-if. Protected
Beta apply may be considered only after all human inputs, prerequisite foundation
steps, cloud what-if review, and environment approval are satisfied; this review
does not authorize it.

Final preservation: Backend contains 62 Deployment C/review files (17 tracked
modifications, 45 untracked), Frontend remains five (two tracked modifications,
three untracked), both indexes contain zero entries, both HEADs remain the
review baselines, and both final diff checks pass. The increase from 58 to 62
Backend files is exactly the two newly affected health source/test files, the
corrected tracked migration harness, and this independent review document.
