# Deployment C1 Azure IaC Foundation

| Item | Result |
|---|---|
| Status | Implemented and locally validated; no Azure deployment performed |
| Coordinated baseline | `v1.4.0-alpha.2` |
| Backend baseline | `a76b39d1037821e0c7370f441e8a4e1580c14226` |
| Frontend baseline | `f96a38c78e006b0395d8da0ca92791cf26e78008` |
| IaC owner | Backend repository, shared by the coordinated platform |
| IaC system | Resource-group-scoped Bicep |
| Local compiler | Bicep CLI `0.46.1` (`545b338e2c`) |
| Cloud resources created | None |
| Non-claim | This is not Development, Beta, or Production deployment approval |

## Scope and decisions

Deployment C1 implements only the Azure foundation required before identities,
data services, or workloads exist. It defines an Azure Container Registry, a
VNet and reserved subnets, an Azure Container Apps managed environment, and the
Log Analytics workspace required for ACA platform-log wiring. It creates no
Container App, job, database, Key Vault, Managed Identity, role assignment,
media store, Application Insights component, DNS record, or certificate.

Bicep was selected over Terraform and Azure CLI scripting because the target is
Azure-only, current ACA resources have first-party ARM types, resource-group
deployment history provides a native audit surface, and there is no separate
remote state backend to secure. Terraform would be reasonable for a future
multi-cloud platform but would add state lifecycle and provider-version
operations now. CLI scripts remain orchestration helpers, not infrastructure
source of truth.

The root template is deliberately `resourceGroup` scoped and assumes an
approved resource group exists. This avoids subscription-wide create privileges
for normal environment deployments. Subscription, tenant, resource-group,
region, budget, owner, and policy values are not invented by this package.

## Source structure

```text
infra/
  bicepconfig.json
  main.bicep
  modules/
    acr.bicep
    container-app-environment.bicep
    logging.bicep
    network.bicep
  environments/
    development.bicepparam
    beta.bicepparam
  README.md
scripts/
  test-deployment-c1-iac.ps1
```

The two parameter files are compileable, non-secret examples. Their region and
suffix values are explicit non-deployable placeholders. CIDRs are examples that
must receive platform/network approval before a what-if or deployment.

## Naming and tags

Names derive from a lowercase application identifier, `dev` or `beta`
environment code, and short lowercase suffix. Globally scoped registry names
remove hyphens and remain within the ACR limit. Commit SHAs do not enter mutable
resource names.

Mandatory tags are `application`, `environment`, `component`, `managed-by`, and
`project`; an optional coordinated release tag may be supplied. Additional
non-sensitive tags cannot override the mandatory application/environment/
management identity. Tags must not contain secrets, user data, or credentials.

## Azure Container Registry

The registry has administrative access and anonymous pull disabled. Its Beta
default is Standard: this supplies a private registry namespace at lower
complexity while its public endpoint remains reachable only through
authenticated Azure/RBAC operations. C2/C3 will grant narrowly scoped Managed
Identity pull/push roles; C1 creates no credential or role assignment.

Canonical repositories are `novelverse-api`, `novelverse-migrations`, and
`novelverse-web`. ACR repositories materialize when an approved image is first
pushed; C1 outputs these names as a contract and pushes nothing. Future workload
references must use `<login-server>/<repository>@sha256:<digest>`. Mutable
`latest` is prohibited; SemVer remains an alias bound by the coordinated release
manifest.

Basic lacks the capacity/networking path selected for the shared Beta
foundation. Standard is the minimum default. Premium is required before ACR
Private Link, geo-replication, or the preview untagged-manifest retention policy
is selected. Retention is disabled and its duration is zero until policy is
approved because automatically deleting an untagged manifest can break a
digest-based rollback. SKU and policy remain parameterized.

## Network and ACA environment

One environment VNet contains only three justified subnets:

- an ACA infrastructure subnet delegated to `Microsoft.App/environments`;
- a subnet reserved and delegated for PostgreSQL Flexible Server in C2; and
- a subnet reserved for later approved private endpoints.

The example VNet is `/24`, the workload-profile ACA subnet is `/27`, the future
PostgreSQL subnet is `/28`, and the private-endpoint subnet is `/27`. Static
validation proves the examples are well-formed, inside the VNet, and do not
overlap. These ranges are examples, not an allocation claim. C2 must add the
PostgreSQL private DNS zone/link and C2/C3 must make the final ACR/Key Vault
private-access decision.

The ACA environment uses workload profiles, VNet integration, an external
environment boundary, and a Consumption profile by default. It contains no
apps, jobs, scaling rules, or revision configuration. Zone redundancy remains
false for the minimum Beta baseline. Because the environment's network and zone
choices are creation-time/high-replacement decisions, Production must use a
separately reviewed environment design rather than toggling Beta in place.

The Beta workload contract remains one steady API replica with its hosted
Notifications worker and process-local limiter. The frontend may scale
independently. C1 records this contract but does not create app-level scale
settings; those belong to C3. Temporary revision overlap is not a Production
horizontal-scaling claim.

## Same-origin routing, DNS, and TLS

Azure Container Apps exposes stable managed-environment rule-based routing. The
C3 route will use an environment-level custom host, a `pathSeparatedPrefix`
`/api` rule targeting the API without a prefix rewrite, and default `/` routing
to the frontend. This preserves existing `/api/v1/...` paths and the build-once
relative-API contract. A native ACA route is the minimum Beta edge; Azure Front
Door/Application Gateway is not needed merely to split these two paths and
remains a later WAF/global/private-origin decision.

C1 does not create the route because neither target Container App exists and no
domain or certificate is approved. It emits a non-secret routing contract only.
C3 must create `Microsoft.App/managedEnvironments/httpRouteConfigs` after the
apps exist, enforce external HTTPS, bind an approved custom domain/certificate,
disable API response caching, and deployment-test host/path/forwarded-header
behavior. Parameter examples contain an empty domain and do not request an
automatic certificate. No DNS zone, record, or HTTP fallback is created here.

## Logging foundation

One environment-scoped Log Analytics workspace supplies ACA platform log
wiring. Resource-context access is enabled. Public ingestion/query endpoints
remain enabled with Azure authorization in the minimum C1 foundation; private
monitoring links are a later policy/cost decision. Retention `0` intentionally
means the platform default because no policy duration is approved. C4 owns
OpenTelemetry/Application Insights, dashboards, alerts, privacy-safe telemetry,
and final retention policy.

The ACA ARM resource consumes the workspace shared key internally through a
resource function. The key is not a template parameter, output, file, or log
value. No application obtains that key.

## Parameters and outputs

Inputs cover application/environment/suffix/location, optional coordinated
release and tags, VNet/subnet CIDRs, ACR SKU/retention, ACA workload profile and
zone choice, Log Analytics SKU/retention, and optional future domain/certificate
intent. They contain no subscription ID, tenant ID, resource group, credential,
secret, certificate, or hostname assumption.

The output contract contains only resource-group/location, VNet and subnet IDs,
ACR ID/name/login server/repository names, Log Analytics ID/name, ACA environment
ID/name/platform domain/static IP, and non-secret routing/topology contracts. It
emits no registry key, workspace key, token, password, connection string, or
certificate material.

## Validation evidence

`scripts/test-deployment-c1-iac.ps1` performs bounded, side-effect-free checks:

- compiles the root Bicep and both parameter files;
- validates environment codes, name-safe example values, approved minimum SKUs,
  CIDR containment/non-overlap, and the `/27` ACA minimum;
- verifies the compiled template contains exactly the intended foundation
  resource families;
- verifies ACR admin/anonymous access are disabled and the immutable digest
  contract exists;
- rejects Container Apps, PostgreSQL servers, Key Vault, role assignments, and
  Application Insights as out of C1 scope;
- rejects `latest`, secret-like literals, and secret-like output names; and
- removes its generated templates from a unique temporary directory.

Local result on 2026-08-08: **PASS** with Bicep `0.46.1`; root and two parameter
files compiled, four required resource families were present, example CIDRs were
valid/non-overlapping, secure ACR controls were present, out-of-scope resource
count was zero, and secret-like literal count was zero.

Azure CLI and a logged-in Azure context were not present. Resource-group
`validate` and `what-if` are therefore **PENDING**, not passed. They require
approved real parameters and separate cloud authorization; no resource was
created or mutated during C1.

## CI, drift, promotion, and rollback contracts

Bicep is source of truth. Portal-only mutations to managed resources are not a
normal operating path. A future Deployment C workflow will compile/lint on PR,
validate packaged templates on main, and use OIDC plus protected GitHub
environments for resource-group `what-if`, approval, and apply. It uses no Azure
client secret. Scheduled/manual what-if becomes drift evidence; Azure deployment
history supplements, but does not replace, reviewed source.

C3 receives the immutable API, migration, and frontend digests produced by
Deployment B and deploys ACR references by digest. It never rebuilds application
images. Rollback inputs are the previous approved release manifest/digests and
ACA revision traffic state; database compatibility remains a migration gate.

Changing resource suffix, registry name, VNet address space, subnet delegation,
ACA environment network, zone mode, or location may replace or strand durable
platform resources. Such changes require a reviewed what-if, backup/migration
preconditions where data exists, and explicit approval. C1 does not add deletion
locks because that would obstruct Development teardown before ownership policy
is defined; protected Beta/Production locks are a later deliberate decision.

## Cost and complexity

The direct C1 cost drivers are the ACA environment/workload profile, Standard
ACR, Log Analytics ingestion/retention, and VNet networking. Consumption,
Standard ACR, no gateway, no private endpoint, no zone redundancy, and service-
default log retention are the minimum Beta-safe structural defaults, not a cost
approval. Premium ACR, private links, zone redundancy, and Front Door/Application
Gateway require measured security/availability needs and budget approval.

## Independent C1 review

The C1 scope was reviewed for Azure service validity, same-origin feasibility,
registry authentication, ingress/TLS boundaries, subnet overlap, future RBAC,
hardcoded identifiers, secret exposure, digest immutability, replacement risk,
and unnecessary Production complexity.

Findings after correction:

- Critical: 0
- High: 0
- Medium: 0
- Low: 0
- Informational: 4

Informational boundaries are: Standard ACR uses an authenticated public endpoint;
the route/domain/certificate remain intentionally deferred until C3 target apps
exist; workspace retention uses the unapproved-policy-safe platform default; and
cloud validate/what-if awaits an approved Azure context. None is represented as
a deployed or Production-ready control.

The initial local compile review found and corrected two C1 design defects before
approval: experimental Bicep assertions were removed in favor of stable
decorators plus executable cross-parameter tests, and the Log Analytics SKU was
moved into the provider's `properties` schema. Compilation is warning/error free
after correction.

## Remaining gates

Deployment C2 still owns managed PostgreSQL, private DNS, least-privilege database
roles, Key Vault, Managed Identities/RBAC, JWT/cursor/database secret contracts,
rotation, and the serialized migration-job environment integration.

Post-C1 note (2026-08-09): Deployment C2 now implements and locally validates
those cumulative resources/contracts; see
`DEPLOYMENT_C2_IDENTITY_DATABASE_MIGRATION.md`. The statements above remain the
historical C1 boundary. The C1 regression script now checks its original ACR,
network, ACA-environment, logging, naming, and exclusion invariants inside the
cumulative C1+C2 template instead of rejecting legitimate C2 resource types.

Deployment C3 still owns API/frontend apps, native same-origin route creation,
custom domain/TLS, exact CORS/proxy behavior, Beta single-API scale enforcement,
registry pulls, durable media, and deployed smoke. Deployment C4 still owns
OpenTelemetry/Application Insights, dashboards/alerts, deployed-stack E2E,
promotion/rollback exercise, and operational validation. Deployment D retains
the Production worker/limiter, data policy, backup/restore, capacity, deletion,
dead-letter, and runbook gates.

## Azure references reviewed

- [Azure Container Apps rule-based routing](https://learn.microsoft.com/en-us/azure/container-apps/rule-based-routing)
- [Rule-based routing with custom domains](https://learn.microsoft.com/en-us/azure/container-apps/rule-based-routing-custom-domain)
- [Managed environment HTTP route configuration resource](https://learn.microsoft.com/en-us/azure/templates/microsoft.app/2026-01-01/managedenvironments/httprouteconfigs)
- [Azure Container Apps networking](https://learn.microsoft.com/en-us/azure/container-apps/networking)
- [Azure Container Registry service tiers](https://learn.microsoft.com/en-us/azure/container-registry/container-registry-skus)
- [Azure Container Registry retention policy](https://learn.microsoft.com/en-us/azure/container-registry/container-registry-retention-policy)

These references establish platform capabilities, not deployed NovelVerse
resources. API versions, limits, regional availability, and costs must be
revalidated with approved environment parameters before cloud apply.
