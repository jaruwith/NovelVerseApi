# Deployment C3 Application Platform Foundation

| Item | Result |
|---|---|
| Scope | API/Frontend ACA, same-origin route, ingress/TLS contract, durable media, Beta topology, and validation foundation |
| Coordinated baseline | `v1.4.0-alpha.2` |
| Backend baseline | `a76b39d1037821e0c7370f441e8a4e1580c14226` |
| Frontend baseline | `f96a38c78e006b0395d8da0ca92791cf26e78008` |
| Azure apply | Not authorized and not performed |
| Cloud validate/what-if | Pending Azure CLI/auth plus approved resource group, region, and real parameters |
| Non-claim | No Development, Beta, certificate, DNS, secret, registry image, or Azure resource is deployed |

## Preserved decisions and deployment gate

C3 extends the cumulative C1+C2 resource-group-scoped Bicep source. It preserves
Azure Container Apps, private PostgreSQL 16, Key Vault/Managed Identity, one
steady Beta API replica, the API-hosted Notifications worker, relative `/api`,
digest-only promotion, and migration-free API startup.

`deployApplicationPlatform`, `migrationGateApproved`, and
`apiReadinessGateApproved` default to `false` in both examples. Migration
approval permits durable media and the API revision. The Frontend revision and
route remain gated until the orchestrator separately verifies API provisioning
and readiness. These are infrastructure guardrails, not self-attested job or
health results: future CD must verify the coordinated manifest, publish/import
the exact images, execute the C2 manual migration job, verify its successful
terminal result and database state, deploy the API, and prove readiness before
advancing the second gate.

The version tuple is one coordinated release plus three distinct immutable
identities: migration, API, and Frontend. Each resulting reference is
`<environment ACR>/<canonical repository>@sha256:<64 lowercase hex>`. Parameter
examples use deliberately malformed placeholders and cannot be enabled. Static
tests reject tags, missing/malformed digests, and mutable references. The root
template independently strips the exact prefix and every lowercase hex digit,
then calls Bicep `fail()` if any enabled image is not exactly
`sha256:<64 lowercase hex>`; direct template use therefore cannot bypass the CD
preflight.

## API Container App and Beta topology

`api-container-app.bicep` defines one non-root Deployment A image on port 8080,
using the C2 API user-assigned identity for ACR pull and runtime-vault references.
It has no migration command. Non-secret configuration includes release identity,
JWT issuer/audience/lifetimes, exact worker settings, cursor key IDs, the
expected database pool budget, optional Development CORS origin, and the mounted
media root.

Beta fixes `minReplicas=1` and `maxReplicas=1`; root decorators and C3 tests
reject every other value. The hosted worker remains enabled with the current
2-second poll, batch 100, concurrency 4, 30-second lease, 10-second renewal,
eight attempts, and `5,30,120,600,3600,3600,3600` retry schedule. Process
evidence is disabled. There is no C3 worker app or public worker endpoint.

The application uses ACA single revision mode. The old revision serves until
the new revision passes readiness, then traffic switches and the old revision is
deactivated. Old and new API replicas may coexist briefly. Public process-local
limits may therefore temporarily approach twice the nominal quota; PostgreSQL
leases, ownership checks, renewal, advisory coordination, and `SKIP LOCKED`
protect worker completion. Multiple active API revisions must not be retained.

Liveness calls dependency-free `/api/v1/health/live` after 15 seconds, every 15
seconds, with a three-second timeout and three failures. Readiness calls
`/api/v1/health/ready` after 10 seconds, every 10 seconds, with a five-second
timeout and six failures. Readiness includes bounded PostgreSQL connectivity;
temporary database failure removes traffic but does not make liveness fail. A
60-second termination grace period exceeds the locally proven sub-second worker
shutdown and allows request/lease cancellation.

## Frontend Container App

`frontend-container-app.bicep` deploys the exact standalone Node image to port
3000 with the C2 pull-only identity. It has no secrets and no
`NEXT_PUBLIC_API_BASE_URL`; deployed browser calls remain relative `/api`.
Liveness/readiness both use dependency-free `/health`. Single revision mode and
the readiness gate avoid switching traffic before the standalone server is
available. Development and Beta examples use one to two replicas; the root
contract bounds both values to one through three so the Frontend can scale
independently without multiplying API workers or limiters.

## Same-origin routing, ingress, TLS, and domain

Current Microsoft provider truth was rechecked before implementation. The stable
`Microsoft.App/managedEnvironments/httpRouteConfigs@2026-01-01` child resource
supports the approved graph and supplies a platform FQDN even without a custom
domain. Rules are ordered deterministically:

1. case-insensitive `pathSeparatedPrefix: /api` targets the API and performs no
   prefix rewrite;
2. a final `prefix: /` catch-all targets the Frontend.

Thus `/api/v1/health/live` and all `/api/v1/...` paths reach the API, while
`/health`, `/`, `/login`, and `/notifications` reach Next. No current product
WebSocket endpoint exists; a future WebSocket consumer must verify upgrade and
timeout behavior without changing route precedence.

The current stable ACA routing contract explicitly permits an environment route
to target a Container App whose own ingress is internal. The API therefore uses
`external: false`: its individual ACA FQDN is not an alternate public entry point,
while `/api/*` remains public through the environment route. The Frontend keeps
external ingress for its independently public Beta topology. Both apps use
`allowInsecure=false` and send 100% of their own app traffic to the latest ready
single revision. ACA handles the external HTTPS boundary. Same-origin is
the supported browser path and remains an application-routing contract, not an
authorization mechanism.

The route works on its generated hostname for Development. `customDomainName`
and `customDomainCertificateResourceId` are optional and empty in examples. C3
does not create DNS or certificate material. For an approved Beta host, operators
first obtain the environment IP and verification code, publish the required
A/CNAME and TXT proof, provision or import the ACA environment certificate, then
pass its resource ID and bind it to the route. Automatic managed-certificate
issuance similarly requires DNS proof before binding; no placeholder claims that
proof exists.

## Forwarded headers and CORS

ASP.NET processes only `X-Forwarded-Proto` before HTTPS redirection, with
`ForwardLimit=1`. ACA documents that ingress overwrites this field, but it does
not publish a stable ingress-proxy CIDR. C3 therefore does not mislabel the ACA
infrastructure subnet as a proxy allowlist: the middleware accepts the one
platform-owned protocol field at the otherwise unreachable Kestrel boundary.
It never consumes `X-Forwarded-For` or `X-Forwarded-Host`, and
`ASPNETCORE_FORWARDEDHEADERS_ENABLED` is not used.

No current API authorizes on client IP, creates external auth redirects, or
generates material absolute URLs; media URLs remain root-relative. Deployed
smoke must prove ACA supplies `https` and that no redirect loop exists.

Normal deployed browser traffic is same-origin and needs no CORS permission.
Beta supplies an empty origin list. The Development example retains exactly
`http://localhost:3000` for supported local cross-origin work. Existing policy
allows credentials only with exact origins, exact methods/headers, and never a
wildcard.

## Secrets, PostgreSQL, and private Key Vault path

The API references four C2 runtime-vault contracts: runtime database connection,
JWT signing key, current cursor key, and the optional previous cursor key during
an approved overlap. Secret values never enter Bicep parameters or outputs. The
Frontend has no secret. The database connection secret must encode the C2 Beta
runtime pool maximum of 30, runtime role, private PostgreSQL FQDN/database, and
`SSL Mode=VerifyFull`; the migration secret remains separately capped at five.
C3 passes the non-secret expected maximum into the revision, and Production
startup rejects a connection string whose `Maximum Pool Size` differs. Readiness
and the four hosted lanes share the runtime pool rather than adding a second
pool.

The workload-profile ACA environment is injected into the same VNet whose
private DNS links resolve `privatelink.vaultcore.azure.net` and the delegated
PostgreSQL server zone. Microsoft ACA documentation supports user-assigned-MI
Key Vault references and VNet access to private endpoints. Secret resolution
therefore has a feasible data path to the private-only C2 vault. It remains a
high-risk cloud validation item: first `validate/what-if` and deployed readiness
must prove RBAC propagation, DNS, private endpoint reachability, and versionless
reference refresh before Beta. Public Key Vault access is not enabled as a
fallback. Secret reference changes are application-scope changes and require a
new revision or controlled revision restart to load updated environment values.

## Durable media

The existing `IMediaStorage` implementation needs filesystem create-new, stream
read/range delivery, existence, and delete semantics under a configurable root.
Uploads are at most 10 MiB, content types are inspected JPEG/PNG/WebP, keys are
opaque `yyyy/MM/<guid>.<ext>`, traversal is rejected, and public reads flow only
through `/api/v1/media-assets/{id}/content`. Azure Blob would require a new
provider and transaction/failure review. Azure Files is therefore the smallest
safe Beta change.

C3 creates a Standard LRS StorageV2 account, SMB file share, file private
endpoint, a cloud-aware `privatelink.file.${az.environment().suffixes.storage}`
zone/link (which compiles to `privatelink.file.core.windows.net` for public
Azure), ACA environment storage definition, and read/write API volume at
`/var/lib/novelverse/media`. Public
network access and blob public access are disabled, network ACL default is deny,
HTTPS/TLS 1.2 is required for service APIs, SMB is restricted to 3.x with
encrypted channels, and Microsoft-managed encryption at rest is explicit. The
share is never directly public or browser-writable.

ACA does not currently support MI authentication for its Azure Files mount. The
environment storage definition therefore requires a storage-account key. Bicep
obtains it with `listKeys()` inside ARM; the value is not a parameter, source
literal, output, or application environment variable. This broad platform-held
credential is the accepted Beta limitation and must be rotated through a
reviewed environment-storage update. The API identity receives no Storage data
role because the platform, not application code, performs the mount.

Application delete removes an unreferenced file then marks its database asset
deleted; referenced assets are rejected. Account deletion orchestration is not
implemented, so orphaned media remains possible after partial failure or future
privacy workflows. The file share must be included in backup/restore and
database/media compatibility planning. No retention, soft-delete duration,
legal-hold, orphan sweep, or Production backup policy is invented in C3.

## Rollout, promotion, and rollback

Future rollout order is fixed:

1. verify the coordinated immutable release manifest and attestations;
2. import/push the exact archives to the canonical ACR repositories without a
   rebuild, then record the resulting ACR manifest digests;
3. bind and run the C2 migration job with its exact digest;
4. require successful terminal status and verify database inventory/readiness;
5. deploy the API template revision and wait for readiness;
6. deploy the Frontend revision and wait for `/health`;
7. create/update the environment route and route traffic;
8. smoke public Frontend, API/auth, Notifications, and media;
9. retain the inactive previous revisions within the platform's bounded history
   for compatibility-checked rollback.

Deployment B archives can be loaded and pushed or copied/imported by an OCI-aware
registry tool. Digest preservation is not assumed: Docker/OCI source and ACR may
represent indexes/manifests differently. Promotion records source archive digest,
attestation/SBOM hashes, source manifest digest, and the resulting ACR digest;
ACA always deploys the latter. ACR import is acceptable only from a trusted
reachable registry and after comparing the copied manifest/provenance linkage.

Frontend rollback selects/reactivates the previous digest/revision. API rollback
does so only after checking the old image against the migrated schema and current
media layout. Database rollback is forward-fix unless an individual `Down` is
explicitly reviewed safe. Media changes must remain backward compatible or be a
separate traffic gate.

Image, environment variables, scale, and volume/template changes create ACA
revisions. Ingress, revision mode, registry credentials, and secret definitions
are application-scope changes and do not create a revision. Secret rotation must
deliberately create/restart a revision before relying on the new value. The
environment-scoped route and environment storage definition are outside an app
revision; changing a volume mount still changes the API template and creates a
revision. Rollback evidence must therefore record app revisions plus route,
secret-version, and environment-storage configuration.

## Validation foundation and gate closure

`test-deployment-c3-iac.ps1` compiles root plus Development/Beta parameters and
checks apps, identities, digest-only images, 1/1 API scale, worker settings,
secrets, probes, single revision mode, HTTPS, routing cases, migration gating,
private durable media, and C4/D exclusions. `test-deployment-c3-local-topology.ps1`
uses a temporary Node router only for validation and checks Frontend/API routes,
live/ready, and a protected API 401. `DeploymentMediaPersistenceTests` proves
write/read/delete across two storage-provider instances sharing one mounted
directory and removes the fixture.

The initial local C3 execution on 2026-08-09 produced:

- C3 source/parameter static checks: PASS (`PASS_STATIC_ONLY`, six route cases,
  eleven digest cases, no secret-like IaC literals);
- Release solution build: PASS with zero warnings/errors after the verified API
  service restart;
- affected configuration/CORS/media/Production-boundary tests: 18/18 PASS;
- local same-origin route/health/auth smoke: PASS;
- migrations: 18, pending model changes: none;
- Bicep compile/lint and C1+C2+C3 compiled regression: PENDING because no Bicep
  CLI is installed and the sandbox cannot retrieve it;
- Docker container-replacement persistence: PENDING because this sandbox cannot
  open the Docker daemon pipe. The bounded provider-replacement persistence test
  passed, but it is not misreported as container-level evidence.

That blocked history is preserved. A later validation session on 2026-08-09
obtained real Docker Engine access and reused the already-approved cached Bicep
binary. It closed both remaining local gates as follows.

### Pinned Bicep compile and cumulative regression

The cached compiler was Bicep CLI `0.46.1 (545b338e2c)` at
`C:\Users\Win11\AppData\Local\Temp\novelverse-bicep-0.46.1\bicep-win-x64.exe`.
Its 117,685,696-byte SHA-256 was
`441d3d6094513acaa8a9be0b96b754d174bc0c19064c7be04e35b87e67b66250`,
which exactly matched the official Microsoft `v0.46.1` GitHub release asset;
Windows also reported a valid Microsoft Corporation Authenticode signature. No
tool was installed or downloaded during this session.

The first pinned compile did not pass. It exposed a real C3 module failure:
the error-level `no-hardcoded-env-urls` analyzer rejected the public-cloud-only
Azure Files private DNS name, and Bicep emitted `BCP422` for `listKeys()` on a
conditional storage resource. The next diagnostic pass also exposed the route
schema warning `BCP187` for unsupported `location`, nullable route output warning
`BCP318`, and required the namespaced `az.environment()` function. The minimum
C3 corrections were:

- derive the Azure Files private DNS suffix from
  `az.environment().suffixes.storage`;
- use the null-forgiving resource contract for `storage!.listKeys()` because the
  ACA storage child and storage account share the exact deployment condition;
- remove unsupported `location` from the HTTP route child module and its unused
  parameter; and
- mark the conditional route output reference non-null only on its true branch,
  then update the C3 assertion for the cloud-aware DNS contract.

After those corrections, root build/lint, Development `build-params`, and Beta
`build-params` each exited zero with no errors or warnings. Both compiled
parameter files preserve all rollout gates as `false`, API scale `1/1`, Frontend
scale `1/2`, the explicit malformed non-deployable digest placeholders, and no
secret-like material. The compiled artifacts were temporary:

- root ARM: 141,356 bytes,
  `sha256:00eff37bc6f6987efc6431736b365575d6a8207ddd0cbb412b8195579efac836`;
- Development parameters: 5,265 bytes,
  `sha256:880af9f6262e57fa02763ffe80be1d3a8c74a6ec179013d420bda67af57936e1`;
- Beta parameters: 5,244 bytes,
  `sha256:832f192fd342caf4be51225a8e42b9cb24cc02f3d0cd83fc7b6057524c279b35`.

The repository C1, C2, and C3 compiled regression scripts all returned `PASS`.
Independent traversal of the emitted ARM also proved exactly two Container Apps,
internal API ingress, externally parameterized Frontend ingress, `/api` before
the `/` catch-all without rewrite, digest-only API/Frontend/migration images,
Beta API `1/1`, both app probe sets, three managed identities, Key Vault
references, migration/readiness gates, private Azure Files, private C1/C2
network/data resources, no startup migration, no separate worker app, no
Application Insights/Redis/C4 or Production resource, and zero unexpected Azure
resource namespaces.

### Real container-replacement media proof

Docker client/Engine `29.6.2` on Docker Desktop `4.83.0` was reachable. The
long-lived `novelverse-postgres` container (`51a556b444e8`) remained running and
was only attached temporarily to the task bridge network; it was not stopped,
removed, or recreated. The task built the current Deployment A Dockerfile as
`novelverse-api:c3-media-persistence-20260809`, then used:

- task bridge `novelverse-c3-media-net-20260809`;
- task volume `novelverse-c3-media-volume-20260809` mounted only at
  `/var/lib/novelverse/media`;
- first API `novelverse-c3-media-api-1`
  (`9419584c312ffce7e7db5252d28635bb74ff432a68a91caf6663250f795c7c3d`)
  on loopback port 5143; and
- replacement API `novelverse-c3-media-api-2`
  (`1f9c1bc104d5b10b14d9334e4fcd59c7b3c9c3d909877c86b6307ad30278986f`)
  on loopback port 5144.

Both containers became live and database-ready as UID/GID `1654:1654`, with a
read-only root, writable bounded `/tmp`, no privileged mode, no Docker socket,
no host networking, and exactly one persistent mount: the task media volume.
The proof used Development sign-in and required-document acceptance, then the
real authenticated multipart media endpoint. It uploaded a generated valid
3-by-3 PNG as media asset `16ec2b11-d85c-4d82-b806-19f1186893db`, logical key
`2026/08/16ec2b11d85c4d82b80619f1186893db.png`, size 132 bytes, SHA-256
`b6de0cd8d800a2d79bef4b1f2520c7eb704e4b68e441a9bbcdec36a2183e664d`.
The first supported content read and mounted-file hash both matched.

The first API was stopped and removed while the named volume remained. The
fresh replacement container had a distinct Docker identity and the same image,
configuration, and durable volume. Authenticated metadata returned 200; the
supported content path and mounted backing file both retained the exact original
hash. Authenticated application delete returned 204, subsequent content returned
404, and the backing file was absent. Credential-value and secret-pattern scans
over 111 first-container and 83 replacement-container log lines found no secret.
A non-secret `Cannot load library libgssapi_krb5.so.2` stderr line was observed
during an earlier log-collection attempt; password-authenticated PostgreSQL
readiness and every application media operation still passed.

The Docker proof did not pass on its first harness attempt: dynamic port
discovery, account activation, the initial hand-authored PNG, and PowerShell
stderr collection each required bounded fixture corrections. Those attempts
created no storage-path defect and their exact test identities/artifacts were
removed. Final cleanup removed both task API containers, the media volume,
bridge attachment/network, image tag, generated PNG/downloads, media/database
fixture, and temporary Bicep outputs. The cached pre-existing Bicep binary and
long-lived PostgreSQL container were preserved. No Azure command or resource
creation occurred. No local C3 validation blocker remains.

Azure CLI, authentication, subscription/resource group/region/domain, real
digests, populated secrets, and certificate proof are absent. Resource-group
validate/what-if is therefore pending and no apply command is authorized. C4
still owns Application Insights/OpenTelemetry, dashboards/alerts, deployed-stack
smoke/E2E, immutable promotion execution, and rollback validation. Deployment D
retains Production multi-replica API, shared limiter, dedicated workers,
retention/legal hold, deletion orchestration, backup/restore exercise, capacity,
complete runbooks, and Production launch.

## Provider references rechecked

- <https://learn.microsoft.com/azure/container-apps/rule-based-routing>
- <https://learn.microsoft.com/azure/templates/microsoft.app/2026-01-01/managedenvironments/httprouteconfigs>
- <https://learn.microsoft.com/azure/container-apps/manage-secrets>
- <https://learn.microsoft.com/azure/container-apps/networking>
- <https://learn.microsoft.com/azure/container-apps/storage-mounts>
- <https://learn.microsoft.com/azure/container-apps/storage-mounts-azure-files>
- <https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0>
- <https://learn.microsoft.com/azure/container-apps/revisions>

These sources establish supported mechanisms, not deployed NovelVerse evidence.
