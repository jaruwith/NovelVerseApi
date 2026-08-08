# Deployment A — Backend Container and Health Foundation

| Item | Result |
|---|---|
| Baseline | `5ded7c576fd8441aa44ffbd9376f65760b35d7e3` on `feature/deployment-architecture` |
| Scope | Deployment A only; no cloud resources, pipeline, migration, or secret provisioning |
| Docker build | PASS |
| Runtime | PASS as UID/GID `1654:1654`, internal port `8080`, read-only root filesystem |
| Health | metadata, liveness, readiness PASS |
| Approval boundary | Local container/health foundation only; not Beta or Production readiness |

## Runtime audit and image

The application targets .NET 10 and publishes `NovelVerse.Api` in Release mode.
The runtime needs the ASP.NET runtime, PostgreSQL connectivity, configuration,
the API-hosted Notifications worker, and an explicit writable media location. It
does not need the SDK, EF CLI, source, tests, User Secrets, or a shell-based
probe. The API still applies no migration during startup.

The multi-stage `Dockerfile` uses these pinned patch tags:

- build: `mcr.microsoft.com/dotnet/sdk:10.0.302-noble` (resolved during proof to
  `sha256:72dd743782f2ae7e5476fd64f6a460045e3998dc862218b80e6944cba79a01b0`);
- runtime: `mcr.microsoft.com/dotnet/aspnet:10.0.10-noble` (resolved during proof
  to `sha256:f1126d438ccc359f51cc6d4701a8deae513856cf10f5fe645d29ea6403dcac6b`).

It restores from project files before copying source, publishes with
`UseAppHost=false`, copies only publish output, listens on `8080`, and runs as
the numeric non-root built-in .NET user. The initial uncached proof transferred
a 2.38 MB build context and completed in 68.962 seconds including base-image
downloads. A cached rebuild completed in 6.990 seconds. The final local image
was approximately 99.17 MB.

Inspection found zero `.cs`, `.csproj`, `.env*`, `secrets.json`, test-named
files, `.git` entries, or installed SDKs under `/app`. Image history contains no
secret build argument or secret value. The container is unprivileged, uses the
normal bridge network, adds no capability, mounts no host path, and needs no
Docker socket.

## Health semantics

- Existing `GET /api/v1/health` remains the compatible service metadata route.
- `GET /api/v1/health/live` returns minimal `{ "status": "Healthy" }` without
  resolving a DbContext or querying an external dependency.
- `GET /api/v1/health/ready` performs `Database.CanConnectAsync` under the
  health-check cancellation token and a three-second registration timeout.
  It returns HTTP 503 and a minimal `Unhealthy` body when PostgreSQL cannot be
  reached.
- Required connection, JWT, cursor, worker, process-evidence, and limiter
  configuration retains startup validation. Readiness does not repeat secret
  validation or reveal configuration.
- Probe responses are anonymous, `no-store`, contain no dependency name,
  hostname, connection string, exception, key ID, or stack trace, and are not
  emitted in product OpenAPI.
- Production HTTPS redirection excludes only the two deployment probe paths so an
  internal HTTP platform probe is not redirected. Edge TLS and trusted forwarded
  headers remain Deployment C responsibilities.

The API-hosted Beta worker is deliberately not a readiness dependency. Invalid
worker/cursor configuration fails startup; queue backlog and dead-letter state
remain metrics/alert conditions. Runtime logs showed the hosted worker reaching
its bounded claim loop. SIGTERM stopped the API and worker in 0.323 seconds with
exit code 0 and no OOM kill.

## Executable database evidence

Focused health tests passed 5/5 against PostgreSQL 16. They prove healthy and
unavailable liveness, healthy readiness, bounded unavailable readiness, existing
metadata regression, anonymous access, no secret response, and no schema
mutation. OpenAPI exclusion is additionally covered by the API discovery test.

An isolated runtime fixture produced this transition:

```text
readiness 200, public schema tables 0
PostgreSQL stopped -> readiness 503, liveness 200
PostgreSQL restarted -> readiness 200
```

The database remained empty, proving container startup and readiness do not run
migrations. The normal Development database separately reports 18 checked-in and
applied migrations, zero pending migrations, and no model change.

## Media storage boundary

`MediaStorage:LocalRoot` was already configurable. The image makes the writable
path explicit as `/var/lib/novelverse/media`, owned by the runtime user. The
read-only proof supplied only bounded tmpfs mounts for `/tmp` and that media path.
This proves mountability, not durability. Ephemeral local media remains prohibited
for Beta/Production; a durable Blob/object store or explicitly governed persistent
volume, backup semantics, and lifecycle policy remain Deployment C gates.

## Validation and reproducibility

- Release solution build: PASS, zero warnings/errors.
- Deployment health and legacy health: PASS.
- Notifications focused regression: 25/25 PASS.
- Full Backend: 255/255 PASS, zero skipped.
- NuGet direct/transitive vulnerability scan: zero findings.
- Docker build and runtime smoke automation: PASS.

Two clean builds produced identical SHA-256 values for all four application
assemblies plus `.deps.json` and `.runtimeconfig.json`. Image IDs differed because
BuildKit attestation/manifest metadata and layer timestamps are not normalized;
the immutable digest built once by Deployment B, rather than an independently
rebuilt image, is the promotion unit.

Docker Scout `1.23.1` is installed but refused CVE analysis without Docker
authentication. No scanner was installed and no finding was suppressed. An
authenticated image CVE scan, SBOM/provenance retention, and policy enforcement
remain blocking Deployment B pipeline work before any Beta artifact promotion.

## Independent Deployment A review

Critical 0, High 0, Medium 0, Low 0.

Informational/accepted boundaries:

- local media is mountable but not a durable deployment store;
- API-hosted worker is the approved one-replica Beta topology only;
- direct product HTTP routes still rely on edge TLS/forwarded-header configuration;
- authenticated image scanning is not available in this local session.

No Deployment A implementation blocker remains. Deployment B may build CI,
versioned immutable artifacts, authenticated scans/SBOM/provenance, and the
serialized migration job. Deployment C still owns ingress, durable media,
Key Vault/Managed Identity, platform health policy, and Beta monitoring.
