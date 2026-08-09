# Deployment C2 Identity, Database, and Migration Foundation

## Status and boundary

Deployment C2 is implemented and locally validated on
`feature/deployment-platform` from Backend baseline
`a76b39d1037821e0c7370f441e8a4e1580c14226` and coordinated release baseline
`v1.4.0-alpha.2`. It extends the cumulative C1 Bicep source; it did not deploy or
mutate Azure, create a secret, run a migration, change the EF model, or implement
an API/frontend Container App, route, media store, dashboard, or Production
topology.

The Backend repository owns shared Azure IaC. Frontend C1 documentation remains
unchanged by C2 because no browser-visible configuration or secret contract
changes: DB credentials, JWT signing material, and cursor HMAC values must never
enter a browser or `NEXT_PUBLIC_*` value.

## PostgreSQL 16 and private networking

`infra/modules/postgresql.bicep` defines Azure Database for PostgreSQL Flexible
Server with stable API `2025-08-01`, engine version 16, password authentication,
TLS `require_secure_transport=on`, public network access disabled, storage
autogrow, configurable 7–35 day backup retention, configurable geo-redundancy,
HA/zones, maintenance window, SKU, and storage. No read replica is created.

The C1 `snet-postgresql` subnet remains delegated only to
`Microsoft.DBforPostgreSQL/flexibleServers`. C2 creates a private DNS zone whose
parameterized name ends in `.postgres.database.azure.com`, links it to the VNet,
and binds the server to both the delegated subnet and zone. A private endpoint is
not added for the selected delegated-subnet model. Future ACA workloads share the
VNet and can resolve the server privately.

Development uses the non-binding example `Burstable/Standard_B1ms`, 32 GiB,
seven-day backup, no HA. Beta uses `Burstable/Standard_B2s`, 32 GiB, seven-day
backup, no HA. These are conservative parameter examples, not approved capacity,
RPO/RTO, availability, or cost commitments. Apply requires reviewing regional
SKU availability, connection capacity, backup policy, maintenance, HA, zones,
PITR, and owner acceptance.

## Database authentication and roles

Beta deliberately uses separate PostgreSQL passwords held in Key Vault rather
than Microsoft Entra database authentication. Current Npgsql setup consumes a
static connection string and has no access-token refresh provider. Entra is a
future hardening option after connection pooling/token refresh is implemented and
tested for both API and migration execution.

Three authorities remain distinct:

- `novelverse_runtime` connects and receives only schema usage plus table DML,
  sequence use, and function execution. It does not own schema and cannot create,
  alter, or drop schema objects.
- `novelverse_migration` owns `public` and creates/changes application schema. It
  is the only normal principal used by the migration artifact.
- the Flexible Server bootstrap administrator creates/rotates roles and executes
  the one-shot role bootstrap. It is never an API/job credential and its ongoing
  lifecycle is an operator-controlled gate.

`infra/database/bootstrap-roles.psql` reads passwords from
`NOVELVERSE_DB_RUNTIME_PASSWORD` and `NOVELVERSE_DB_MIGRATION_PASSWORD`, requires
explicit database/role variables, applies `NOSUPERUSER`, `NOCREATEDB`,
`NOCREATEROLE`, `NOREPLICATION`, and `NOBYPASSRLS`, revokes public schema create,
sets runtime/default privileges under temporary migration-role membership, then
revokes that membership. Operators must suppress SQL statement echo/logging that
could record password-bearing role DDL and rotate/remove bootstrap credentials
under an approved runbook.

The connection-secret provisioning authority must encode bounded Npgsql pools.
Examples reserve 20 runtime/5 migration connections in Development and 30/5 in
Beta. One steady Beta API, its hosted worker and readiness checks share the
runtime pool; migration uses its own pool; administrative/emergency headroom must
be verified against the selected server's actual `max_connections` before C3.

## Key Vault, identities, and RBAC

`infra/modules/key-vault.bicep` defines a Standard Key Vault using Azure RBAC,
no access policies, public access disabled, deny-by-default network ACLs, and a
private endpoint in the C1 private-endpoint subnet. The root instantiates it as
separate runtime and migration vaults so the migration identity cannot read the
runtime DB, JWT, or cursor secrets. Both use the exact linked
`privatelink.vaultcore.azure.net` private DNS zone. Soft delete remains an Azure
safeguard; purge protection is parameterized, false in Development and true in
the Beta example, pending final lifecycle/operator review.

Because public access is disabled at creation, secret provisioning/rotation must
run from an approved VNet-reachable operator or private deployment runner after
private DNS is active. A standard public GitHub-hosted runner cannot be assumed
to seed these vaults. C3 must choose and prove that private operations path; C2
does not weaken the vault firewall to simplify bootstrap.

Three user-assigned identities are explicit:

- API: `AcrPull` and Key Vault Secrets User on the runtime vault only;
- migration job: `AcrPull` and Key Vault Secrets User on the migration vault
  only;
- frontend pull identity: `AcrPull` only.

No workload receives ACR push, Owner, Contributor, Key Vault Administrator, or
registry admin credentials. CI publishing identity remains a separate future CD
binding. No Key Vault secret resource or secret value is in Bicep.

## Secret-name and rotation contracts

The stable, non-secret default names are:

| Secret name | Vault / consumer | Value provisioned by C2 | Rotation boundary |
|---|---|---:|---|
| `database-runtime-connection` | runtime / future API | No | rotate runtime DB password and restart/drain API revisions within pool policy |
| `database-migration-connection` | migration / migration job | No | rotate separately; validate job and bootstrap authority before promotion |
| `jwt-signing-key` | runtime / future API | No | one active symmetric key today; coordinated restart/session policy required |
| `notifications-cursor-current` | runtime / future API | No | all replicas issue/accept the active key ID/value |
| `notifications-cursor-previous` | runtime / future API | No | optional only during approved overlap/rollback |

Refresh tokens are random values whose hashes are persisted; no separate refresh
signing secret exists in current source. No external integration credential is a
required current runtime dependency.

Current JWT validation uses one HS256 key. Key Vault provides secure provisioning
and version history, but the application cannot accept old and new JWT validation
keys simultaneously. C2 does not claim zero-disruption JWT rotation; a policy-
approved session/token window or a later multi-key application change is a C3/
Beta gate.

Notifications maps Key Vault references to
`Notifications__Cursor__CurrentKeyBase64` and, only during overlap, a single
`Notifications__Cursor__PreviousKeys__<key-id>` entry. The non-secret current and
previous IDs map to `CurrentKeyId` and the dictionary key. Existing startup
validation rejects missing/malformed active keys, non-canonical Base64, short
key material, duplicate IDs, and oversized previous sets. Every API replica must
receive one identical revision/keyset.

Cursor rotation remains:

1. create/version the next secret without disclosing it;
2. deploy all future replicas accepting old plus next;
3. verify a privacy-safe configuration revision/keyset fingerprint across them;
4. switch current ID/value and retain the former current as previous;
5. deploy/restart and verify cross-replica cursor compatibility;
6. retire the previous version only after the separately approved overlap and
   rollback window.

Rollback preserves both values and selects the issuer expected by the rolled-back
revision. Cadence and duration are deliberately not invented.

## Serialized migration job

`infra/modules/migration-job.bicep` defines an opt-in manual ACA Job using stable
API `2025-07-01`. It references the reviewed migration repository by
`@sha256:<64-hex-digest>`, uses the migration identity for ACR and Key Vault,
reads only `database-migration-connection`, passes expected database and lock
timeout, has no ingress, and fixes parallelism/completion to 1, automatic retry
to 0, and a bounded execution timeout. Development/Beta examples set
`deployMigrationJob=false` and a visibly non-deployable 71-character digest
placeholder.

The future CD execution order is immutable artifact approval, backup/PITR and
database preconditions, bootstrap/secret presence, protected environment lock,
job create/update with exact digest, manual start, wait for terminal result,
verify migration state, then application rollout. A newer workflow must not
cancel an active migration. The ACA single replica and existing fixed PostgreSQL
session advisory lock provide two more serialization layers. Nonzero exit or
timeout blocks C3 rollout; retry is a reviewed new execution, not automatic.

The existing migration executable still verifies connectivity, expected database
name, exact 18-migration prefix/inventory, lock acquisition, cancellation, and
final state. It never logs the connection string and the API never migrates at
startup.

## Configuration fail-fast

Deployment C2 adds a narrow startup check at the infrastructure registration
boundary. Every connection string must contain Host, Database, and Username.
Outside Development it must also contain a non-placeholder password and use
`SSL Mode=VerifyFull`. Development retains its local non-TLS convenience. JWT
startup now also rejects missing issuer/audience and non-positive access/refresh
lifetimes; its existing key-length and non-Development placeholder checks remain.
Cursor `ValidateOnStart` continues to enforce its active/previous key contract.
Tests prove the database and JWT validation without opening a connection or
disclosing supplied values.

## Parameters, outputs, and safety

Development/Beta `.bicepparam` files contain only non-secret names, topology,
capacity knobs, role names, key IDs, and policy placeholders. The bootstrap
administrator password is read from process environment at deployment evaluation;
runtime/migration/JWT/cursor values are not provisioned at all. Outputs expose
only resource IDs/names, DB FQDN/name, MI client/principal IDs, pool/role contracts,
secret *names*, and migration job identity/image—not password/key/token content.

Bicep uses stable provider APIs: PostgreSQL `2025-08-01`, ACA Job `2025-07-01`,
Key Vault `2025-05-01`, Managed Identity `2024-11-30`, Private DNS `2024-06-01`,
Private Endpoint `2024-05-01`, and RBAC role assignment `2022-04-01`. No preview
API is used.

## Validation and independent review

Local validation uses pinned Bicep CLI 0.46.1. Both cumulative C1 and C2 scripts
compile root plus Development/Beta parameter files into temporary output, then
delete it. C2 checks PostgreSQL 16/private networking/TLS, delegated subnet/DNS,
Key Vault RBAC/private endpoint, exact least-privilege role IDs, separate
identities, secret-name contracts, manual single migration execution, digest-only
identity, no secret-like literals/outputs, and absence of C3/C4 resources.

The independent C2 review found and corrected three issues before approval. First,
default privileges must be established as the migration role, not by assuming
implicit Azure-admin authority; bootstrap now grants temporary membership, uses
`SET ROLE`, and revokes membership before completion. Second, generic `take()`
expressions could truncate the unique suffix or PostgreSQL DNS suffix at maximum
allowed application-name length; Key Vault/job names now reserve suffix space
and the DNS zone preserves its required full suffix. Third, one shared vault
would have let the migration identity read unrelated JWT/cursor/runtime secrets;
the root now creates separate runtime and migration vaults and scopes each
Secrets User assignment independently. Final findings are Critical 0, High 0,
Medium 0, Low 0. Informational boundaries are the phased password-auth
choice, JWT single-key limitation, unapproved capacity/backup/HA values, and
pending first Azure validate/what-if.

Final local evidence on 2026-08-09:

- pinned Bicep 0.46.1 root, Development, Beta, C1 regression and C2 security
  validation: PASS with zero compiler warning/error output;
- Release solution build: PASS, 0 warnings / 0 errors;
- full Backend suite after the DB fail-fast change: 261/261 PASS;
- after the final narrow JWT fail-fast addition, all affected deployment-
  configuration plus Identity tests: 23/23 PASS (10 deployment-configuration
  cases, including four invalid JWT configurations);
- EF pending-model check: no changes, migration inventory 18;
- fresh NuGet direct/transitive vulnerability scan: 0 findings;
- `git diff --check`: PASS; and
- long-lived API metadata/live/ready plus Frontend health: HTTP 200.

The first isolated full-suite attempt produced three repository-root discovery
failures because artifacts were outside the repository and one expected
Production-fixture failure because that test had not supplied the new secure DB
contract. It found no product failure. The Production test now supplies an
obvious `.invalid` test-only host/credential, and the unchanged process evidence
passed when isolated artifacts were placed under the repository. The running
development API was not stopped.

Azure CLI/authentication and an explicitly approved resource group/region are not
available, so cloud validate/what-if remains **PENDING**. This is not represented
as deployed evidence. Azure resources created: **0**.

## Remaining gates

Deployment C3 still owns API/frontend Container Apps, applying identity/secret
references to those apps, same-origin route, external ingress/domain/TLS, exact
CORS/proxy behavior, durable media, enforced one-steady-API hosted-worker Beta
topology, secret population/rotation exercise, registry publication binding,
and deployed smoke. It must also resolve the current single-JWT-key rotation
operating boundary before Beta.

Deployment C4 still owns OpenTelemetry/Application Insights, dashboards/alerts,
deployed-stack E2E, immutable promotion and rollback validation. Deployment D/
Production retains shared rate limiting, dedicated worker, HA/capacity/fillfactor,
restore proof, account-deletion/dead-letter/retention/legal-hold operations, full
runbooks, and final Production approval.
