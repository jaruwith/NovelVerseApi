# Epic 13A Sprint 1 — Creator Dashboard Query Foundation

## Scope

Sprint 1 implements the owner-scoped backend read boundary for the approved
Creator Dashboard architecture:

```http
GET /api/v1/creator/dashboard
Authorization: Bearer <access-token>
```

The action has no route identifier, query parameter, or request body. The
controller derives the current User ID from the verified JWT and passes it to
`GetCreatorDashboardQuery`. A client cannot select or impersonate a Creator
Profile.

This sprint does not add a table, migration, cache, chart, arbitrary analytics
range, revenue feature, notification feature, recommendation, or AI behavior.

## Read model

The required composite response contains:

- creator identity, profile eligibility, visibility, and follower snapshot;
- current non-deleted Story/Episode counts;
- current Bookmark and Like relationship snapshots;
- five recent Stories, five recent drafts, and five recent Episodes at most;
- ten deterministic attention items at most;
- existing-action capability flags;
- the fixed current/previous seven-complete-UTC-day performance comparison;
- grouped `k=5` small-cell suppression with no viewer identity.

`GetCreatorDashboardQueryHandler` rejects non-active accounts, returns an
onboarding-safe response for an incomplete Creator Profile, and composes all
required sections without a partial-response mode.

## Database command budget

A complete-profile response uses exactly nine fixed read-only projection
commands:

1. account, profile, follower, Bookmark, and Like snapshots;
2. Story grouped counts;
3. Episode grouped counts;
4. recent Stories;
5. recent drafts;
6. recent Episodes;
7. bounded attention candidates;
8. qualified/completed session and unique-viewer aggregates;
9. accepted active-time aggregates.

The number of commands does not depend on the number of owned Stories or
Episodes. Queries use `AsNoTracking`, scalar/grouped projections, deterministic
ordering, and bounded `Take` operations. They do not use lazy loading,
`Include`, entity graph materialization, or per-item follow-up commands.

An active incomplete profile returns after the first command because it has no
content authority yet.

## HTTP and OpenAPI contract

- `200 application/json`: `CreatorDashboardResponse`
- `401 application/problem+json`: missing or invalid authentication
- `403 application/problem+json`: account is not active
- `429 application/problem+json`: actor-partitioned read limit exceeded
- `504 application/problem+json`: the two-second request budget expired
- response caching: `Cache-Control: private, no-store`
- read limit: 30 requests per minute per authenticated actor, no queue

The runtime OpenAPI operation declares JWT security, has no request body or
parameters, and contains no `CreatorId` or `UserId` input.

## Sprint 1 evidence

`CreatorDashboardIntegrationTests` uses the repository PostgreSQL
Testcontainers fixture and covers:

- JWT authorization and authentication Problem Details;
- inactive-account forbidden Problem Details;
- empty complete creator;
- incomplete-profile capabilities;
- mixed NOVEL/COMIC/VIDEO counts;
- cross-creator isolation;
- owner visibility of moderation-hidden content;
- aggregate small-cell suppression without viewer identity;
- runtime OpenAPI and absence of creator authority input;
- exactly nine SQL reader commands for a complete response.

The focused Release test command is:

```powershell
dotnet test NovelVerse.Api.Tests/NovelVerse.Api.Tests.csproj `
  -c Release --filter "FullyQualifiedName~CreatorDashboard"
```

## Epic 13B closure

Sprint 2 backend evidence is recorded in
[Epic 13B Dashboard Performance and Privacy Evidence](EPIC_13B_DASHBOARD_PERFORMANCE_PRIVACY_EVIDENCE.md).
It proves the complete UTC boundaries, Engagement semantics, owner-self
exclusion, `k=5` grouped suppression, moderation/lifecycle behavior, actor
isolation, fixed query count, runtime OpenAPI, target-scale plans and latency,
and the actual Release-DLL clean-database flow.

The frontend route and UI implementation is now complete. Final cross-stack
validation and the independent-review checklist are recorded in
[Epic 13 Creator Dashboard Architecture Evidence](EPIC_13_CREATOR_DASHBOARD_ARCHITECTURE_EVIDENCE.md).
Epic 16 remains the boundary for arbitrary date ranges, charts, drill-down
analytics, cohorts, attribution, and export.
