# ADR: Creator Dashboard Caching

- Status: Accepted
- Date: 2026-07-29
- Scope: Private Creator Dashboard response and frontend fetch

## Context

The Dashboard combines current owner-specific content, moderation, capabilities,
Social state, and recent engagement. Cross-user cache leakage is critical risk.
The current frontend keeps access/refresh behavior in its typed client, so a
server component or route-handler BFF cannot safely reuse that browser session
without introducing another token boundary.

## Decision

Use no result cache in Epic 13:

- API response: `Cache-Control: private, no-store`;
- browser/typed client: no-store and no persistence of the response;
- Next.js: no static generation, request memoization, route-handler cache, or
  shared server component cache for dashboard data;
- CDN/reverse proxy: do not store;
- backend: no in-memory or distributed computed-response cache.

The dashboard uses the existing client-side typed API and centralized refresh
logic inside the authenticated `/creator` layout. Navigating back after a
mutation refetches. Engagement appears on a subsequent request; no event-driven
invalidation or live channel is added.

## Alternatives

1. **Private short browser cache** — lowers requests but can display stale
   moderation/capabilities after mutation or logout and complicates session
   isolation.
2. **Actor-keyed backend cache** — can reduce database work but requires safe
   keys and invalidation for profile, Story, Episode, moderation, Social,
   Bookmark, and engagement changes.
3. **Shared/CDN cache** — rejected because the response is owner-specific.
4. **Next.js route-handler BFF** — rejected because it duplicates the current
   client JWT/refresh boundary and increases token exposure.

## Consequences

- Correctness and privacy take precedence over premature latency optimization.
- The database/query design must meet the performance target without a cache.
- A later actor-keyed server cache requires independent threat modeling,
  mutation invalidation proof, cache-key isolation tests, and measured need.
- Logout/session clearing must discard component state and prevent stale
  dashboard rendering.

## Invalidation inputs for any future cache

A future design must cover:

- profile or account eligibility changes;
- Story/Episode create, update, publish, archive, restore, or delete;
- content-readiness changes;
- moderation hide/restore;
- Bookmark, Like, Follow, or privacy unlink;
- engagement rollup/fact acceptance and reconciliation.

Until every input is safely actor-keyed and invalidated, no cache is allowed.

## Invariants

- No shared cache contains a Dashboard response.
- No cache key accepts caller-supplied creator identity.
- A cleared/rotated session cannot reveal the prior user's state.
- Suppression and moderation changes are not hidden by stale cache entries.
- JWTs and response payloads are never logged.

## References

- [Creator Dashboard Architecture](../CREATOR_DASHBOARD_ARCHITECTURE.md)
- [API Strategy](ADR_CREATOR_DASHBOARD_API_STRATEGY.md)
- [Metrics and Privacy](ADR_CREATOR_DASHBOARD_METRICS_PRIVACY.md)
- [Frontend Contract](../../../../novelverse/docs/architecture/CREATOR_DASHBOARD_FRONTEND_CONTRACT.md)
