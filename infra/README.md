# NovelVerse Azure infrastructure

This directory is the shared, Backend-owned Azure IaC source of truth. Deployment
C1 uses resource-group-scoped Bicep and assumes an approved resource group already
exists. Nothing in this directory performs a deployment.

`main.bicep` composes the cumulative C1+C2+C3 foundation:

- one VNet with dedicated ACA, PostgreSQL, and private-endpoint
  subnets;
- one Azure Container Registry with administrative and anonymous access disabled
  (the endpoint remains publicly reachable but requires Entra/RBAC
  authentication in the Standard Beta baseline);
- one Log Analytics workspace for ACA platform log wiring; and
- one VNet-integrated, external ACA workload-profile environment;
- one private PostgreSQL Flexible Server 16 and private DNS zone;
- separate RBAC-authorized runtime and migration Key Vaults, each with a private
  endpoint, so the migration identity cannot read JWT/cursor/runtime secrets;
- separate API, migration, and frontend-pull user-assigned identities with only
  `AcrPull`, plus Key Vault secret-read access for API and migration identities;
- stable database/JWT/cursor secret-name contracts; and
- an opt-in, manual, single-replica migration job that is disabled in examples
  until the reviewed digest, bootstrap roles, and Key Vault secrets exist;
- digest-bound API and standalone Frontend Container Apps, both disabled in the
  examples until the migration gate is explicitly approved;
- a stable environment-scoped `/api` then `/` HTTP route configuration;
- exact 1/1 API scale with the hosted Notifications worker enabled, plus a
  separately bounded Frontend scale; and
- a private Azure Files SMB share mounted at `/var/lib/novelverse/media`, with
  public storage access disabled and its unavoidable ACA mount key resolved
  inside ARM rather than stored or output.

Development and Beta parameter files are non-deployable examples until their
region, suffix, CIDRs, ownership, and policy-controlled values are approved.
They contain no subscription, tenant, resource-group, domain, credential, or
secret. The PostgreSQL bootstrap administrator password is read from
`NOVELVERSE_POSTGRES_ADMIN_PASSWORD` only while compiling/deploying parameters;
it is not stored here. C2 creates no Key Vault secret values.

Compile locally with a pinned/reviewed Bicep CLI:

```powershell
./scripts/test-deployment-c1-iac.ps1 -BicepPath <path-to-bicep>
./scripts/test-deployment-c2-iac.ps1 -BicepPath <path-to-bicep>
./scripts/test-deployment-c3-iac.ps1 -BicepPath <path-to-bicep>
./scripts/test-deployment-c3-local-topology.ps1
```

Cloud validation later uses resource-group-scope `validate` and `what-if`; apply
requires separate authorization and protected GitHub environment approval.

`database/bootstrap-roles.psql` is a separately controlled, one-shot bootstrap
contract. It reads runtime/migration passwords from process environment, keeps
the runtime role free of schema ownership, grants the migration role schema
ownership, establishes runtime DML/default privileges, and removes temporary
bootstrap membership before completion. It is not run by the API or by Bicep.
