# ADR: Creator Dashboard API Strategy

- Status: Accepted
- Date: 2026-07-29
- Scope: Private Creator Dashboard overview only

## Context

The Dashboard always renders creator eligibility, current content state, recent
content, attention, capabilities, current relationship totals, and a fixed
performance snapshot. Every section has the same authenticated owner boundary.
The frontend currently uses one typed client and client-held JWT/refresh
handling. There is no Creator Dashboard endpoint.

## Decision

Add one required composite endpoint:

```http
GET /api/v1/creator/dashboard
```

The endpoint accepts no UserId, CreatorProfileId, range, list limit, or section
selector. A thin API controller derives UserId from verified JWT claims and
calls a dedicated application read contract. Infrastructure executes a fixed
set of bounded, projection-only query groups.

All response sections are required. Empty data is represented by zeros and
empty arrays. Any required query failure fails the request through shared
Problem Details; there is no `200` partial response. The lists are fixed at
5/5/5 content items and 10 attention items. Full management remains on existing
paginated creator endpoints.

## Alternatives

### A. One composite endpoint — selected

Benefits:

- one network round trip and one authorization decision;
- stable page-oriented payload;
- consistent suppression and period semantics;
- centralized timeout, rate limit, cache headers, and observability;
- no frontend waterfall or cross-section owner mismatch.

Trade-off: the application query coordinates several database commands and must
enforce a fixed query budget.

### B. Summary, content, and performance endpoints

Independent refresh could isolate failure, but it adds requests, repeated
authorization, loading-state complexity, inconsistent read times, and more
opportunity for cross-user client-state leakage. It is rejected for the
overview. Epic 16 may define separate drill-down resources.

### C. Composite endpoint with optional sections

This can reduce transfer for partial consumers, but the only approved consumer
needs every section. Section selection expands authorization, caching, testing,
and observability combinations and makes the public contract unstable. It is
rejected.

## Consequences

- The final Epic 13 response is intentionally page-specific but remains a typed
  application read model rather than a frontend route-handler BFF.
- No partial response or independent section retry exists. The frontend offers
  a whole-page retry after transient failure.
- Database commands are fixed by query group and never scale with content row
  count.
- The endpoint is versioned under `/api/v1` and appears in OpenAPI.
- Epic 16 does not extend this endpoint with arbitrary ranges or drill-down;
  it defines dedicated analytics resources.

## Invariants

- Caller identity comes only from verified JWT claims.
- Moderator role never grants creator impersonation.
- Every query is owner-filtered server-side.
- Existing Story/Episode endpoints recheck ownership on navigation.
- Lists and response size are bounded.
- All timestamps and period boundaries are server-generated UTC.
- Shared Problem Details, cancellation tokens, and a bounded read rate apply.

## References

- [Creator Dashboard Architecture](../CREATOR_DASHBOARD_ARCHITECTURE.md)
- [Creator Dashboard Metrics and Privacy](ADR_CREATOR_DASHBOARD_METRICS_PRIVACY.md)
- [Creator Dashboard Caching](ADR_CREATOR_DASHBOARD_CACHING.md)
- [Frontend Contract](../../../../novelverse/docs/architecture/CREATOR_DASHBOARD_FRONTEND_CONTRACT.md)
