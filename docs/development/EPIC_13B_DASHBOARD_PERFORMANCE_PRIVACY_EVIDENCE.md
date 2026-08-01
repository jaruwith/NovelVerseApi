# Epic 13B — Creator Dashboard Performance and Privacy Evidence

## Scope and architecture alignment

Epic 13B closes the backend evidence required by the approved Creator Dashboard
architecture. It does not add a frontend, Creator Analytics, charts, arbitrary
date ranges, identity lists, revenue, notifications, recommendations, export,
or AI behavior.

The implementation remains one authenticated composite endpoint:

```http
GET /api/v1/creator/dashboard
Authorization: Bearer <access-token>
```

The caller identity comes only from the verified JWT. There is no route, query,
or body `CreatorId`, `CreatorProfileId`, or `UserId`. A complete response remains
exactly nine fixed, read-only SQL commands with no partial `200`, `Include`,
lazy loading, entity graph, cache, new table, or migration.

The approved architecture does not define a response-version field, so the
implementation does not invent one. `generatedAt` is the normalized request
instant in UTC and is independent from aggregation boundaries.

References:

- [Creator Dashboard Architecture](../architecture/CREATOR_DASHBOARD_ARCHITECTURE.md)
- [API Strategy ADR](../architecture/adr/ADR_CREATOR_DASHBOARD_API_STRATEGY.md)
- [Metrics and Privacy ADR](../architecture/adr/ADR_CREATOR_DASHBOARD_METRICS_PRIVACY.md)
- [Caching ADR](../architecture/adr/ADR_CREATOR_DASHBOARD_CACHING.md)
- [Sprint 1 Query Foundation](EPIC_13A_SPRINT_1_DASHBOARD_QUERY_FOUNDATION.md)

## Period and metric semantics

The current period is the seven complete UTC calendar days ending at today
`00:00:00Z`, end-exclusive. The previous period is the immediately preceding
seven complete UTC days. They do not overlap. Today is intentionally absent.
Creator-local time, machine timezone, and daylight-saving transitions do not
move either boundary. Content timestamps remain UTC instants that the client
may format separately.

Deterministic PostgreSQL tests use a controlled `TimeProvider` and prove:

- an event exactly at a period start is included;
- an event one tick before the start is excluded;
- an event at today `00:00:00Z` is excluded;
- equivalent UTC and offset clock values produce identical boundaries;
- changing `generatedAt` within a day does not change aggregation;
- current and previous periods remain adjacent and non-overlapping.

Performance metrics have these exact meanings:

| Metric | Semantics |
|---|---|
| Qualified views | Qualified Episode sessions whose server `qualified_at` is in the period |
| Unique viewers | Distinct privacy-safe `(viewer kind, UserId or anonymous digest)` among those qualified sessions, across all eligible owned Episodes |
| Active read seconds | Server-accepted seconds belonging to a session qualified in that period and accepted inside the same period |
| Completed sessions | Qualified-in-period sessions whose type-specific completion transition occurs before that period end |
| Completion rate | Completed sessions divided by qualified views; unavailable with no denominator |

NOVEL, COMIC, and VIDEO retain the Engagement Foundation's qualification and
completion transitions. Rejected or zero-accepted activity adds no active time.
Unsupported completion is not synthesized.

The accepted-active total persisted on each Engagement session is the
transactionally maintained sum of its accepted activity facts. The dashboard
uses that authoritative derived total for ordinary sessions and reconciles raw
facts for any session whose lifetime crosses a comparison boundary. Regression
coverage seeds facts before current start, at current start, and at today start
on one session and proves that only the in-period accepted fact contributes.
This preserves fact semantics while avoiding per-session fact reads at scale.

Follower, Like, and Bookmark values are exact current relationship snapshots
for non-deleted owned content. They are outside the period performance object
and are not described as seven-day events or deltas.

## Owner exclusion and privacy

Authenticated activity where the session `UserId` equals the creator's user ID
is excluded consistently from qualified views, distinct viewers, accepted
active time, completion inputs, and suppression sample size. The same creator
acting on another creator's content is an ordinary viewer.

Anonymous owner activity cannot be recognized without adding fingerprinting.
It remains eligible under the existing anonymous digest semantics. The
implementation adds no IP capture, fingerprint, raw anonymous identifier, or
identity linkage.

Responses contain no viewer, session, digest, IP, liker, follower, activity, or
moderator identity. Sequential Creator A and Creator B requests prove that
Stories, Episodes, engagement, Likes, Bookmarks, and followers never cross the
owner boundary. The query service holds no static response state and introduces
no cache. Existing privacy unlink and deletion ordering remains compatible;
relationship removal changes only the affected current snapshot.

## Small-cell suppression

The fixed engineering threshold is `k=5` distinct qualified viewers per period:

- zero viewers returns exact zero and `NO_ACTIVITY`;
- one through four returns `SMALL_CELL`;
- five or more returns eligible values.

Suppression covers the complete performance group. Numeric values, deltas, and
ratios are `null`, never zero. The response includes a stable availability,
reason, threshold, and per-value suppression flag. If either comparison period
is a small cell, both periods and all deltas are withheld so neighboring fields
cannot be differenced to reconstruct the cell. Social and Bookmark snapshots
remain available because they expose no audience identity or period activity.

## Lifecycle and moderation

- Hidden Stories and Episodes remain owner-visible with moderation markers.
  Their public actions are disabled, internal notes and moderator identity are
  absent, and historical eligible performance remains subject to suppression.
- Archived Stories remain owner-visible and their historical eligible
  performance remains available. Existing lifecycle capability rules determine
  actions.
- Deleted Stories and Episodes are absent from overview counts, lists,
  attention, relationship snapshots, and performance. Their title and ID do not
  leak.
- A hidden Creator Profile retains its authenticated owner dashboard, reports
  hidden profile status, and disables the public-profile capability.
- Draft content remains operational content but has no public performance.

Attention output is capped at ten, sorted deterministically by severity,
recency, target, and reason, and deduplicated by target/reason. Tests cover
hidden Story/Episode, draft Story without an Episode, published Story without a
public Episode, and existing type-specific missing-content readiness. No
invented stale-publishing cadence, AI advice, moderation notes, or publish
redesign exists. Capabilities remain the approved `CanManageProfile`,
`CanCreateStory`, per-Story `CanAddEpisode`, per-item edit, and public-link
flags.

## HTTP, limiting, timeout, and OpenAPI

The Dashboard has an actor-partitioned fixed-window limit of 30 authenticated
reads per minute with no queue. Deterministic tests prove requests 1–30 succeed,
request 31 returns `429 application/problem+json` with a positive
`Retry-After`, the rejected request executes zero dashboard SQL, and exhausting
Actor A does not affect Actor B.

Successful responses set `Cache-Control: private, no-store`. No browser, server,
or CDN shared cache path exists. `401`, `403`, `429`, and `504` responses contain
Problem Details and no private dashboard payload.

The endpoint has a two-second request timeout. The cancellation token flows
through the controller, handler, and every query. A blocked-store integration
test observes cancellation and proves a bounded timeout returns only
`504 application/problem+json`, never a partial `200`.

Runtime OpenAPI proves:

- bearer security;
- no request body or caller-authority parameter;
- `200 CreatorDashboardResponse`;
- `401`, `403`, `429`, and `504` Problem Details media types;
- nullable suppressed metrics and explicit period fields;
- no Creator Analytics or public identity-list endpoint.

## Fixed command count

A complete response remains nine SQL commands:

1. creator/profile and current relationship snapshots;
2. Story counts;
3. Episode counts;
4. recent Stories;
5. recent drafts;
6. recent Episodes;
7. bounded attention candidates;
8. qualified/completed sessions and privacy-safe unique viewers;
9. accepted-active totals with boundary-crossing fact reconciliation.

Command interception proves exactly nine both for a minimal creator and after
adding 25 more Stories and Episodes. Serialization issues no additional
command. Rate-limit rejection issues none.

## Target-scale fixture

`CreatorDashboardPerformanceEvidenceTests` is opt-in through
`NOVELVERSE_RUN_DASHBOARD_SCALE=1`; the normal suite does not incur its setup
cost. It uses disposable PostgreSQL 16, applies all migrations from zero, bulk
seeds with deterministic `generate_series`, and always removes the container.

The full measured dataset was:

| Data | Rows |
|---|---:|
| Owned Stories | 1,000 |
| Episodes | 20,000 |
| Engagement sessions | 1,000,000 |
| Accepted activity facts | 3,000,000 |
| Daily viewer facts | 750,000 |
| Viewer users | 10,000 |
| Likes | 100,000 |
| Bookmarks | 99,900 |
| Follows | 100 |
| Combined relationships | 200,000 |

Bulk seed duration was 113.87 seconds in the final measured Docker Desktop
environment. Container startup and migration time are excluded from endpoint
latency.

## EXPLAIN ANALYZE and index decision

Each of the nine captured commands was replayed with
`EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)`. Only concise plan summaries are
retained; raw multi-megabyte plans are not tracked.

| Group | Execution |
|---:|---:|
| 1 | 26.186 ms |
| 2 | 0.251 ms |
| 3 | 3.870 ms |
| 4 | 0.364 ms |
| 5 | 0.134 ms |
| 6 | 12.516 ms |
| 7 | 2.245 ms |
| 8 | 119.975 ms |
| 9 | 98.726 ms |

Recent-content and attention output remain bounded. Ownership and lifecycle
predicates are present in every group. There is no N+1, row explosion,
unbounded response sort, or large activity-fact sequential scan. PostgreSQL
chooses bounded sequential scans for the target creator's 1,000 Stories,
20,000 Episodes, and the relevant Episode-session subset because that target
owns the measured content; those scans remove non-Episode/out-of-period rows
before privacy aggregation.

Evidence-gated candidates were evaluated only inside disposable databases:

1. `(story_id, qualified_at) WHERE qualified_at IS NOT NULL` plus
   `(server_accepted_at, session_id)` was not selected usefully and left warm
   p50/p95 at 599/614 ms before the boundary reconciliation optimization.
2. `(qualified_at, story_id) WHERE qualified_at IS NOT NULL` was selected but
   did not materially improve the final session plan; warm p50/p95 regressed
   from the comparable 250/257 ms baseline to 260/267 ms.

Both candidates add write amplification and storage without measured benefit.
No existing index was missing from the successful final plan, so Epic 13B adds
no speculative index and no migration.

## Endpoint latency and size

Ten cold measurements clear Npgsql pools between calls. After ten warm-up
calls, 100 warm measurements form the warm sample.

| Measurement | Result | Target |
|---|---:|---:|
| Cold p50 | 245.453 ms | informational |
| Cold p95 | 516.975 ms | < 900 ms |
| Cold maximum | 516.975 ms | < 2,000 ms |
| Warm p50 | 222.145 ms | < 250 ms |
| Warm p95 | 227.487 ms | < 500 ms |
| Warm maximum | 230.112 ms | < 2,000 ms |
| Response body | 9,528 bytes | <= 65,536 bytes |
| SQL commands | 9 | <= 12 |

The client timeout was three seconds for evidence collection; the actual API
request budget is two seconds. Every measured request completed within both.

## Clean-database Release proof

The existing Release proof now includes Creator Dashboard assertions:

1. starts disposable PostgreSQL 16 and proves the public schema is empty;
2. applies all 12 migrations from zero and proves none are pending;
3. starts the actual `NovelVerse.Api.dll` Release output on an ephemeral
   loopback port with isolated configuration;
4. requires five consecutive health `200` responses;
5. runs the repository's real API smoke script and requires `PASS`;
6. seeds Creator A, Creator B, mixed NOVEL/COMIC/VIDEO content,
   draft/published/hidden/archived/deleted states, current/previous engagement,
   and Social/Bookmark snapshots;
7. proves Creator A suppression at four viewers and availability at five;
8. proves Creator B receives none of Creator A's private content or metrics;
9. proves `private, no-store`, actor-isolated rate limiting, and Problem Details;
10. stops the Release process and disposes the container and temporary media.

The proof uses no mock server or fake persistence. The connection string is
created only by Testcontainers and credentials are not logged. The long-lived
development database connection is never supplied to the proof.

## Automated evidence inventory

The focused Creator Dashboard suite contains 25 passing test cases:

- HTTP authorization, inactive account, empty/profile-incomplete responses;
- mixed content, owner isolation, moderation, query count, limiter, cache,
  timeout, and runtime OpenAPI;
- deterministic period, metric, owner-self, lifecycle, and `k=5` semantics;
- privacy unlink, account deletion, sequential cross-owner isolation, stable
  attention, and capabilities;
- the opt-in target-scale plan/latency harness (a no-op unless explicitly
  enabled).

The clean Release proof is additionally exercised by
`SocialCleanDatabaseReleaseTests`, because that proof already owns real process
startup, smoke, privacy deletion ordering, and disposable resource cleanup.

## Remaining limitations and frontend implications

- Anonymous owner activity may remain because recognizing it would require
  prohibited fingerprinting.
- Exact anonymous uniqueness is limited to the existing protected digest and
  does not claim cross-device identity.
- No response version is present because the approved contract defines none.
- There is no advanced Analytics, mini-series, chart, arbitrary range,
  drill-down, export, or viewer identity.
- The frontend must distinguish `null`/suppressed from zero, label periods as
  UTC, keep snapshot counts separate from period metrics, honor capability
  flags, and never fall back to mock dashboard data.

The separately authorized frontend implementation is complete. Final
cross-stack validation and the independent-review checklist are recorded in
[Epic 13 Creator Dashboard Architecture Evidence](EPIC_13_CREATOR_DASHBOARD_ARCHITECTURE_EVIDENCE.md).

## Final evidence rerun

The final evidence task reran the 100% target-scale fixture rather than relying
only on the original stored measurements. The fixture again contained 1,000
Stories, 20,000 Episodes, 1,000,000 sessions, 3,000,000 activity facts, 750,000
daily viewer facts, and 200,000 relationships.

Fresh results were: cold p50 `238.79 ms`, cold p95/max `514.31 ms`, warm p50
`218.85 ms`, warm p95 `222.86 ms`, warm max `230.68 ms`, response `9,528`
bytes, and exactly nine commands. All targets passed. All nine plans were
recaptured; the largest groups remained the qualified-session and active-time
aggregates, no activity-fact sequential scan occurred, and the evidence still
does not justify an index migration.
