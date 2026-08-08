# Deployment B Independent Review

Date: 2026-08-08

Decision scope: reviewed local commits, feature-branch push, pull requests, and the first GitHub-hosted CI runs only

Release baseline: `v1.4.0-alpha.1`

## Baseline and reviewed scope

The review began with clean indexes and no staged files on
`feature/deployment-architecture` in both repositories. Backend remained at
`5ded7c576fd8441aa44ffbd9376f65760b35d7e3` with 27 cumulative Deployment
Architecture/A/B dirty files. Frontend remained at
`bd3c6c7fab18dc4773900fa73f97659b18ebf4f0` with 22 cumulative Deployment
Architecture/A/B dirty files. Both branches tracked their matching remote at
ahead/behind `0/0`; initial `git diff --check` passed.

Every dirty file was inventoried and hashed before validation. The reviewed
Backend scope comprised architecture/ADRs, Deployment A Docker and health
foundation, two GitHub workflows, the migration executable/image and proof
scripts, component/coordinated manifest tooling, source/image vulnerability
gates, and A/B evidence. The Frontend scope comprised architecture/product
documents, Deployment A standalone container/health/same-origin boundary,
three GitHub workflows, component-manifest/build-once tooling, tests, and A/B
evidence. No Azure resource, ACA manifest, Key Vault material, production
secret, distributed limiter, durable-media implementation, schema migration,
or other Deployment C/D implementation was present.

## Workflow and trust review

The five workflows have intentionally separate roles:

| Workflow | Trigger | Trust and concurrency | Purpose |
|---|---|---|---|
| Backend PR validation | Pull request to `main` | `contents: read`; per-PR group; superseded run cancelled | .NET 10 restore/build, 255-test path, model/migration inventory, NuGet gate, migration proof, manifest tests, whitespace |
| Backend immutable artifacts | Push to `main`, `v*` tag, manual | `contents: read`, `id-token: write`, `attestations: write`; ref group; no cancellation | Source gates, API/migration images, exact archives, Trivy, SPDX, migration artifact, manifest, hosted attestation/upload |
| Frontend PR validation | Pull request to `main` | `contents: read`; per-PR group; superseded run cancelled | `npm ci`, aggregate tests, lint, typecheck, build, audits, manifest tests, whitespace |
| Frontend immutable artifacts | Push to `main`, `v*` tag, manual | `contents: read`, `id-token: write`, `attestations: write`; ref group; no cancellation | Source gates, standalone image/archive, Trivy, SPDX, component manifest, hosted attestation/upload |
| Coordinated Browser E2E | `v*` tag or manual Backend ref | `contents: read`; ref group; no cancellation | Disposable PostgreSQL, exact Frontend ref plus public Backend ref, migration executable, real-stack Browser E2E |

There is no deployment trigger. No workflow uses `pull_request_target`, a
production/cloud secret, a registry credential, package write permission,
cloud OIDC, PR metadata in a shell command, or an artifact downloaded from an
unrelated run. PR jobs cannot mint attestations or publish packages. Artifact
creation, scan, manifest generation, attestation, and upload occur in one
trusted job, avoiding cross-run artifact substitution. Cache use is limited to
setup-node's lockfile-backed npm cache; `npm ci` still enforces the lockfile.

Fresh actionlint `1.7.7` validation accepted all five workflows. Each external
action is pinned to a 40-character commit. Read-only upstream tag checks matched
the documented releases for checkout `v4.2.2`, setup-dotnet `v4.3.1`,
setup-node `v4.4.0`, setup-buildx `v3.11.1`, Trivy Action `0.35.0`, artifact
attestation `v2.4.0`, and upload-artifact `v4.6.2`. No floating action reference
was found.

## Immutable artifacts, scanning, SBOM, and provenance

The workflows check out the triggering commit and use the full commit SHA as
the only component image tag. `latest`, `main`, and other mutable deployment
identities are rejected by the manifest contracts. Buildx emits a single
`linux/amd64` loadable image; the workflow compares the loaded image identity
with Buildx metadata before saving the exact archive. The same archive becomes
the Trivy input and the hashed manifest subject. A coordinated SemVer is an
approval alias; deployment remains digest-based and preserves the distinct
Backend and Frontend repository commits.

The API, migration, and Frontend runtime archives were rebuilt and rescanned
locally during this review with the checksummed Trivy `0.73.0` binary. All
three returned zero High/Critical OS or library findings, including unfixed
findings. SPDX JSON parsed successfully and contained 126 API packages, 135
migration packages, and 35 Frontend packages. Fresh review SBOM hashes were:

- API: `DB53CC9EF38B4EC69BFEEB97F215646D6D6D35DBC7A26CA67AC683238CE2B809`
- migration: `D2B25D0005F68854ED6307A63C7527854EB64D52CA9A0350110427B589C564A7`
- Frontend: `263B745A5EB14DE9D7AD5C56A865F529F229927D0973A99126E0FA7E9357C541`

These are local review artifacts, not release identities. The workflows pin
Trivy Action `0.35.0` and request Trivy `0.73.0`, scan the exact saved archive,
include fixed and unfixed High/Critical findings, and use exit code `1`; a DB
download or scanner failure therefore cannot be interpreted as a clean scan.
Source-level NuGet and npm gates remain independent requirements.

GitHub artifact attestation is restricted to trusted main/tag/manual artifact
runs and uses hosted OIDC rather than a repository private key. Its subject
paths bind the image archives, component manifest, migration executable, and
SPDX files; scan-report hashes are bound through the attested component
manifest and retained in the same artifact set. No hosted attestation or
retention result exists yet.

## Migration review

`NovelVerse.Migrations` is a .NET 10 one-shot executable built from the same
Backend source and the same EF migrations assembly as the API. It requires a
runtime connection string and explicit expected database name, checks both the
configured and connected database name, verifies the compiled inventory of 18
migrations and the reviewed last migration, and accepts only an exact prefix of
that history. An empty database is intentionally supported; a foreign or
out-of-order migration history fails closed. It never downgrades and the API
still does not migrate at startup.

The executor obtains the deterministic PostgreSQL session advisory lock
`hashtextextended('novelverse-schema-migrations-v1', 0)` before reading/applying
history. The lock wait is bounded, cancellation covers Ctrl+C and SIGTERM, and
connection/process death releases the session lock without a permanent row.
Code review confirmed `MigrateAsync` is reachable only while that lock is
owned. The concurrent proof starts two executors against one empty database;
the separate lock-contention proof demonstrates that a contender cannot pass
the same lock, and the final history contains exactly 18 distinct rows.

Fresh disposable PostgreSQL 16 evidence passed clean database creation,
concurrent executors, already-current verify-only behavior, invalid connection,
insufficient privilege, foreign history, bounded lock contention, API readiness,
and confirmation that API startup did not alter migration history. The
migration container independently applied/verified all 18 migrations, ran
read-only and non-root, and returned exit `130` after SIGTERM while waiting for
the lock. Connection credentials were not emitted.

Database-name matching is a guard, not an environment identity system: an
operator could still supply credentials to a different server containing an
identically named empty database. Deployment C must bind the job to the intended
environment, Managed Identity/secret, network, approval, backup/PITR
precondition, and deployment serialization. That operational boundary does not
weaken the executable's foreign-history or expected-name checks.

## Manifest and coordinated release review

Component manifests require full repository commits, commit-equal image tags,
SHA-256 image digests, exact archive/SBOM/scan hashes, and workflow run identity.
The Backend component also requires the migration executable hash and migration
image digest/archive/SBOM/scan hashes. The coordinator requires exactly one
Backend and one Frontend component with the same coordinated version while
retaining their different commits and digests.

The automated Backend manifest test covers a valid coordinated manifest,
mutable tag rejection, malformed digest rejection, and missing SBOM rejection.
Its result object previously made the dedicated migration-identity fixture look
executed even though the test contains no such mutation. The implementation
evidence document was corrected during this review. A separate independent
negative invocation removed `backend.migration` from an otherwise valid
manifest and confirmed `New-CoordinatedReleaseManifest.ps1` failed closed.
This closes the reviewed behavior without claiming the absent automated fixture;
adding that fixture later is test hardening, not a safety prerequisite for the
first CI run.

The coordinated manifest is the authority that binds version X to Backend
commit/digest A, Frontend commit/digest B, and the Backend migration identity.
The separate repository artifact jobs produce component manifests only;
Deployment C must consume and approve the coordinated manifest and must never
infer coordination from matching SemVer alone.

## E2E, process, and performance evidence placement

The Browser E2E workflow uses synthetic PostgreSQL/JWT/cursor configuration and
the existing complete real-stack assertions. It cannot receive production
secrets and preserves `mockFallbackDetected` failure behavior. A tag run uses
the same coordinated tag in both public repositories. A manual result is valid
release evidence only when `backend_ref` is a reviewed full commit or immutable
coordinated tag and the resolved Backend checkout SHA is recorded with the
Frontend run SHA; a mutable branch-name manual run must not be treated as
coordinated approval evidence.

Notifications process/crash evidence remains Windows/manual or release evidence
when worker, lease, ownership, cursor, or process-harness semantics change.
Million-row, worker throughput, Mark All, privacy cleanup, SQL/index, and their
harness changes invalidate the corresponding prior performance evidence. The
architecture explicitly ties reuse to semantic paths/hashes rather than a
version label. These expensive proofs are not forced into every PR.

## Fresh validation

- Backend Release build: PASS, zero warnings/errors.
- Backend full suite first attempt: 254/255; the million-row Community fixture
  timed out while competing with the isolated Frontend install/build. This was
  not accepted as green.
- Backend full suite isolated rerun: PASS, 255/255, zero skipped, 3m47s.
- NuGet direct/transitive gate: PASS, zero affected packages; negative High
  fixture also PASS.
- EF model check: no pending model changes; migration inventory remains 18.
- Migration executable and clean/concurrent/failure proofs: PASS.
- Backend, migration, and Frontend container builds/smokes: PASS; non-root,
  read-only-root paths, and migration SIGTERM behavior preserved.
- Build-once multi-slot proof: PASS for Backend and Frontend without image-ID
  changes between safe runtime configurations.
- Frontend isolated `npm ci`: PASS.
- Frontend aggregate tests: PASS, 272 Vitest plus 4 Community Node = 276/276,
  zero skipped.
- Frontend lint, typecheck, production build, full npm audit, and production npm
  audit: PASS; audits reported zero vulnerabilities.
- Actionlint: PASS for all five workflows.
- Fresh exact-archive Trivy/SBOM validation: PASS, zero High/Critical findings.

## Findings and decision

Current blockers by severity:

- Critical: 0.
- High: 0.
- Medium: 0.
- Low: 0.
- Informational: the automated Backend manifest test lacks a dedicated missing-
  migration mutation even though production validation rejects it; the manual
  independent proof and documentation correction above make the evidence
  boundary explicit.
- Informational: the ASP.NET runtime emitted an optional GSS library-load warning
  during local password-authenticated PostgreSQL smoke. The reviewed password/
  TLS path passed; any future GSS/Kerberos authentication decision requires a
  separate image compatibility review.

Deployment B is approved for reviewed local commits, feature-branch push, PRs,
and the first remote CI execution. This is not approval to merge without remote
evidence, promote artifacts, deploy Beta, or deploy Production.

The following remain remote-CI/merge gates and are explicitly **PENDING**:

- first GitHub-hosted Backend and Frontend PR workflow runs;
- first trusted Backend and Frontend artifact workflow runs;
- hosted Trivy execution against the retained archives;
- GitHub artifact retention/download integrity;
- GitHub artifact attestations;
- coordinated remote Browser E2E with both resolved repository identities; and
- inspection of hosted logs/artifacts to confirm no platform-only portability,
  permission, cache, or retention defect.

Deployment C remains blocked until these first remote gates pass and Deployment
B is reviewed and merged. Deployment C still owns registry/ACR publication,
ACA resources and same-origin ingress/TLS, Key Vault/Managed Identity,
environment-bound migration orchestration and backup/PITR preconditions,
managed PostgreSQL, durable media, monitoring/alerts, and Beta configuration.
Production additionally retains the dedicated worker/shared limiter,
privacy/account-deletion orchestration, retention/legal hold, backup/restore,
capacity, rollback, and operational runbook gates defined by the Deployment
Architecture.
