# Deployment B — CI, Migration, and Immutable Artifact Evidence

| Item | Result |
|---|---|
| Baseline | `5ded7c576fd8441aa44ffbd9376f65760b35d7e3` on `feature/deployment-architecture` |
| Scope | CI/release foundation, immutable Backend and migration artifacts, SBOM/scan/provenance contract, and migration validation only |
| Local source validation | PASS |
| Migration proof | PASS against disposable PostgreSQL 16 |
| Image scan | PASS locally with Trivy `0.73.0`, zero High/Critical findings |
| Remote CI | Not executed; first approved commit/push remains an independent gate |
| Approval boundary | No registry, Azure resource, environment deployment, Production secret, or Production readiness claim |

## Event and trust model

GitHub Actions is the single selected CI system. `backend-pr.yml` runs on pull
requests to `main`; `backend-artifacts.yml` runs for `main`, coordinated version
tags, or an explicit manual request. Pull-request runs use only synthetic local
configuration, a disposable PostgreSQL container, and a read-only token. They do
not use `pull_request_target`, cloud credentials, production keys, a registry
password, or an OIDC permission.

Superseded pull-request runs are cancelled per PR number. Artifact runs use a
separate ref-scoped concurrency group and deliberately do not cancel an active
run. Deployment C must add an environment-scoped concurrency group around the
actual migration/deploy operation so a newer release cannot interrupt a schema
mutation.

Every external action is pinned to a full commit SHA with its reviewed release
in a comment. Workflow-level permissions are `contents: read`; only the trusted
artifact workflow adds `id-token: write` and `attestations: write` for GitHub
artifact provenance. It has no `packages: write` because Deployment B retains
artifacts instead of publishing to a cloud registry.

The Dockerfile frontend syntax image, .NET SDK build image, and ASP.NET runtime
image are also pinned to the exact digests used by the local scan. Human-readable
version tags remain beside those digests for upgrade intent.

## PR and release gates

The Backend PR gate performs:

- pinned .NET `10.0.302` tool setup, tool/project restore, Release build, and the
  complete Backend test project;
- exact 18-migration inventory and EF model-drift check;
- direct and transitive NuGet vulnerability reporting parsed as a blocking JSON
  gate (the reporting command's exit code alone is not trusted);
- the disposable migration artifact/serialization/failure proof;
- artifact-manifest contract tests; and
- the reviewed PR-range whitespace check.

The artifact workflow repeats source validation from a clean checkout, builds
the API and migration images once, saves their exact OCI image archives, scans
those archives, generates SPDX JSON SBOMs, creates the component manifest,
attests retained files through GitHub artifact attestations, and uploads the
complete evidence set. It does not push an image or mutable `latest` tag.

Complete Browser E2E is a coordinated tag/manual release gate in the Frontend
repository. Notifications multi-process/crash evidence remains a Windows manual
or release gate when relevant semantic hashes change. Million-row, Mark All,
worker-throughput, and privacy-cleanup proofs remain manual/release evidence,
not routine PR load.

## Immutable identity and build-once promotion

The canonical image tag is the full 40-character repository commit SHA. The
immutable deployment identity is the resulting `sha256:` image digest, not the
tag. OCI source, revision, and coordinated-version labels are applied at build.
A coordinated SemVer is an alias binding separate Backend and Frontend commits
and digests; it never substitutes for either digest.

Local metadata-file validation proved Buildx records a loadable single-platform
manifest digest for both image targets. The cached proof produced:

- API manifest `sha256:e16078dac6dc8c8ad579e3e127bafb70280584ea12466c3e83790f9d16d10916`;
- migration manifest `sha256:0040150b376ea4b4998104831409d07aaf6f1d83e477609048e88d256952bd41`.

These are local validation identities, not release identities. The release
workflow records fresh values for its exact commit. BuildKit's implicit
multi-manifest provenance is disabled for the local image archive so the
metadata digest and retained archive describe one platform consistently;
the workflow also compares each loaded image ID to the metadata digest before
saving it. GitHub then attests the retained files explicitly.

`test-deployment-b-build-once.ps1` ran one exact API image ID under two safe
runtime logging configurations without rebuilding. Both container smokes
passed, and the image ID remained
`sha256:34014e72105728031297b07ed939eea8a41d928702776e280b96f5ea22118632`.
Backend configuration remains runtime supplied, so Development and Staging do
not require different image contents.

## Image security, SBOM, and provenance

The workflow uses the SHA-pinned Aqua Security Trivy Action release `0.35.0`
with Trivy `0.73.0`. It scans each saved image archive, fails on any fixed or
unfixed High/Critical OS or library vulnerability, and emits SARIF plus SPDX
JSON. The source-level NuGet scan remains an independent gate.

Local exact-archive validation found zero High/Critical findings in both the API
and migration images. The API SBOM contained 290,578 bytes with SHA-256
`70CB0E1EC0939FFE6688C10789F50B71B2517FCDA47B3D2170995944486A65FD`;
the final SIGTERM-aware migration SBOM contained 311,536 bytes with SHA-256
`4E25D066CB8FCC4D8BC296425ADF6B1E4F52366323C5F1C6322FE376B19691FC`.
No finding is ignored or suppressed. This replaces the unauthenticated local
Docker Scout limitation with an exact offline-archive scanner path that works in
both local validation and secretless CI.

GitHub artifact attestation binds workflow identity and source context to exact
retained artifact hashes without a repository signing private key. It can only
be executed by GitHub after an approved push; local validation proves the action
pin, permissions, subject paths, and manifest contract, but does not claim a
remote attestation exists.

## Dedicated migration artifact

`NovelVerse.Migrations` is a .NET 10 one-shot executable built from the same
Backend commit and EF migrations assembly as the API. The Dockerfile exposes a
separate `migration` target on the ASP.NET runtime image; no SDK is present at
runtime. Both API and migration targets run as UID/GID `1654:1654`. The local
images were approximately 99.17 MiB and 97.92 MiB respectively.

The executable requires a runtime connection string and an explicit expected
database name. It verifies that:

- the connection-string database and actual `current_database()` both match the
  expected name;
- the compiled inventory is exactly 18 migrations ending at
  `20260804090851_NotificationsA1MarkAllPerformance`;
- existing history is an exact prefix of that inventory; and
- final applied history equals the inventory with zero pending migrations.

It takes a session-level PostgreSQL advisory lock derived from the stable
`novelverse-schema-migrations-v1` namespace before reading/applying migration
state. Lock waiting is bounded and configurable from 1–600 seconds. The open
connection holds the lock for the EF operation; shutdown releases it explicitly
or through connection teardown. API startup remains migration-free.

Errors return non-zero, category-specific codes without printing connection
details. There is no downgrade command. `--verify-only` is an already-current
check and fails on an empty or partially migrated database. Ctrl+C and Linux
SIGTERM cancel the bounded operation and return exit code 130; advisory lock and
connection ownership are released during teardown.

## Executable migration evidence

`test-deployment-b-migrations.ps1` uses a disposable `postgres:16-alpine`
container and isolated publish directories. It proved:

- two concurrent executors safely produced exactly 18 distinct history rows;
- an already-current database returns no-op success with zero pending;
- invalid connectivity fails non-zero;
- insufficient schema privilege fails non-zero;
- foreign/incompatible history fails closed;
- a held advisory lock causes the bounded lock-timeout exit;
- a Release API starts ready after migration; and
- API startup does not change migration history.

`smoke-deployment-b-migration-container.ps1` separately ran the packaged
non-root migration image, applied all 18 migrations, and verified the same image
in no-op mode with a read-only root and bounded `/tmp` tmpfs. PostgreSQL may
report an optional Kerberos/GSS native-library
warning in the minimal runtime; password/TLS PostgreSQL connectivity and the
migration result are unaffected, and no GSS authentication is claimed.
The same smoke held the advisory lock, sent SIGTERM to the waiting job, and
proved bounded exit 130 without an orphan container.

Production backup/PITR readiness and the least-privilege managed migration role
are Deployment C platform preconditions; this package deliberately does not
invent Azure APIs or credentials.

## Release and coordinated manifests

`New-DeploymentComponentManifest.ps1` rejects a mutable image tag, missing or
malformed digest, missing archive/SBOM/scan, invalid commit, and a Backend
manifest without migration identity. It records repository, source commit,
coordinated version, image digest/archive hash, SBOM hash, scan hash, migration
executable/archive hash, migration-image digest and evidence, and workflow run
identity.

`New-CoordinatedReleaseManifest.ps1` combines one Backend and one Frontend
component manifest. It requires the same coordinated version but correctly
allows distinct repository commits and image digests. Contract tests cover a
valid coordinated manifest plus mutable tag, malformed digest, and absent SBOM
failures. The independent Deployment B review separately removed the Backend
migration identity from a valid manifest and confirmed that the coordinated
manifest command failed closed; the current automated contract test does not
contain that dedicated negative fixture. Deployment C will consume these
manifests to select registry digests; it must not rebuild them.

## Local workflow and security review

Actionlint `1.7.7` accepted both Backend workflows. Underlying restore/build,
tests, model checks, vulnerability scan, Buildx image/archive creation, Trivy
scan, SPDX generation, migration proofs, component/coordinated manifest tests,
and container smoke are locally executable. The first GitHub-hosted run,
attestation verification, artifact retention, and future registry association
remain explicit remote-CI gates.

Security review results after fixes:

- Critical: 0.
- High: 0.
- Medium: 0.
- Low: 0.
- Informational: remote attestation and hosted-run evidence await the first
  approved commit/push; Deployment C still owns registry/ACA/secret identity.

The review found one Medium evidence defect before closure: the original NuGet
workflow step invoked the reporting command but relied on its process exit code,
which does not reliably fail when vulnerable packages are listed. The final
workflow uses `test-nuget-vulnerabilities.ps1` to parse the direct/transitive JSON
report and fail on every affected package entry. A synthetic High fixture proves
the failure path; the fresh real report contains zero affected packages.

No `pull_request_target`, untrusted privileged token, interpolated PR title or
branch in a shell command, build secret, shared writable release cache, floating
action, broad token permission, scanner bypass, or API startup migration was
found. PR jobs have no production secret or cloud dependency.

## Remaining boundaries

Deployment B is locally implementation-complete but is not independently
approved until this cumulative dirty inventory is reviewed. A future reviewed
commit/push must produce the first remote workflow run before merge/promotion.
Deployment C still owns ACR/ACA publication and identity, environment ingress
and TLS, Key Vault/Managed Identity, managed PostgreSQL and database roles,
durable media, monitoring/alerts, and Beta configuration. No Beta or Production
readiness is claimed here.

## First GitHub-hosted execution (2026-08-08)

The first approved push preserved the local-only evidence above and exposed two
hosted portability defects. Backend PR run `31259461119` failed because one
clean-database test launched `powershell.exe` on Ubuntu; commit
`6f5f517dca43d9d3eeef6c19091a49def54a6784` selected `pwsh` on non-Windows
runners. The hosted artifact workflow could not be dispatched before it existed
on the default branch, so commit `a1e288b213b6ee66703be8525153c56037f144dd`
added the trusted feature-branch push trigger. Its first hosted artifact run
`31260361925` then failed 254/255 when the existing million-row Community
performance test timed out while reading after 6 minutes 55 seconds. The same
source subsequently passed 255/255 in hosted PR validation; no product or
performance threshold was changed to conceal that failure. A later artifact run
`31260770840` proved the full source, migration, image, and smoke path but failed
the SARIF step because Trivy's SARIF mode did not inherit the requested severity
filter. Commit `d99053d867fcb147f2d6a0a6a8740832173a6212` set
`limit-severities-for-sarif: true`; no vulnerability was suppressed and the
scanner still exits non-zero for every High or Critical result.

The final hosted Backend PR validation run `31261072724` passed at commit
`d99053d867fcb147f2d6a0a6a8740832173a6212`. The final immutable-artifact run
`31261070912` passed in 11 minutes 5 seconds and included 255/255 tests, the
NuGet direct/transitive gate, the disposable PostgreSQL migration proof, API and
migration image builds, packaged migration smoke, exact-archive Trivy scans,
SPDX 2.3 SBOMs, component-manifest generation, GitHub attestations, artifact
retention, and the whitespace gate.

The retained component manifest binds workflow run `31261070912` and the exact
source commit to:

- API image digest
  `sha256:9f71188c296114a55844232112655bf8b295df5c62f793838ce6789d7152deca`
  and archive SHA-256
  `04e2992fe01622dce1345d522555f4f1fafc4eff6342476eeb17e26eaac6f4cc`;
- migration image digest
  `sha256:b9ccfae1a964ccc44984c30a33852655a1248602d4eacec47d732c4cecd1b56b`
  and archive SHA-256
  `7e493000bbb1dadfdb63d4697432b1d903d252264a67224cdf790fe66e72f291`;
- migration executable archive SHA-256
  `79baaa1172515f9f0af2698d44fd56371ed0b778d4e8431e4d084a405bce40c2`;
- API and migration SPDX hashes
  `e3494d880513a009d4506409fd5477e4a053dfd2b2a0d988df3855fe2aa3cff2`
  and
  `4d4b6bceae92e4a92b9abce6fb3ae32b12d74f9481197acd231e082f939d8058`.

The retained GitHub artifact was downloaded from the same run, was non-empty,
and every archive, SBOM, and SARIF hash matched the manifest. Both SARIF files
parsed with zero results. `gh attestation verify` accepted all six attested
subjects while enforcing repository `jaruwith/NovelVerseApi`, signer workflow
`.github/workflows/backend-artifacts.yml`, source commit
`d99053d867fcb147f2d6a0a6a8740832173a6212`, and a GitHub-hosted runner.

The only final hosted annotation is GitHub's Node 20 action-runtime deprecation
notice for several fully SHA-pinned actions, which GitHub currently executes on
Node 24. It is a future action-pin maintenance item, not a failed security gate.
No production secret, token, or connection string was found in reviewed logs.
