# ADR: Deployment Platform and Workload Topology

- Status: Accepted for implementation planning
- Date: 2026-08-08
- Baseline: `v1.4.0-alpha.1`

## Context

NovelVerse currently runs as a Next.js Node server, an ASP.NET Core API with an
API-hosted Notifications worker, and PostgreSQL 16. The repositories have no
container or cloud deployment implementation. Notifications introduced proven
multi-process worker semantics but left shared rate limiting, worker deployment
ownership, key distribution, and operational monitoring as launch gates.

The project needs a managed path that supports immutable web workloads, a
one-shot migration job, eventual worker separation, private PostgreSQL, secret
management, probes, and rolling revisions without prematurely acquiring a full
Kubernetes control-plane burden.

## Decision

Use Azure Container Apps for the Beta platform and initial Production path, with
Azure Database for PostgreSQL Flexible Server compatible with PostgreSQL 16,
Azure Key Vault/Managed Identity, a private network boundary, and Azure Monitor/
Application Insights with OpenTelemetry-compatible instrumentation.

Use ACA environment custom-domain rule-based routing as the initial public edge:
the path-separated `/api` route targets the API and the default route targets the
frontend. Preserve the API path and disable edge caching for authenticated API
traffic. Front Door/WAF is deferred until a reviewed threat, global routing,
private-origin, availability, or cost requirement justifies it.

Beta uses one steady API replica with the existing hosted worker enabled. This
preserves exact process-local rate limits and accepts reduced API availability as
an explicit Beta constraint. The frontend remains independently deployable.

Production uses multiple API replicas only after a shared limiter is present.
The API disables its hosted worker and a dedicated worker workload runs the same
bounded leased processing implementation with at least two replicas, subject to
database connection budgets. Migration remains a separate one-shot job.

AKS is deferred until measured requirements for policy, networking, isolation,
multi-service operations, or scale exceed Container Apps. App Service remains a
viable simplification but is not selected because worker and migration job units
are less explicit. VM/docker-compose is a local/lab reference, not a managed
Production target.

## Consequences

- API, frontend, worker, and migration lifecycles can be isolated and promoted as
  immutable revisions.
- Beta cannot claim high availability while constrained to one API replica.
- Worker extraction requires a host/entry-point implementation but no outbox,
  event, lease, retry, or materialization redesign.
- Shared limiting and dedicated workers are Production gates, not optional scale
  optimizations.
- Container, managed-service, network, identity, monitoring, and cost ownership
  must be implemented and approved separately.

## Reconsideration triggers

Re-evaluate AKS or another platform only with evidence such as Container Apps
limits on network/policy requirements, sustained scale/cost disadvantage,
service-mesh or custom scheduling needs, or an organizational Kubernetes platform
that removes rather than adds operational burden.
