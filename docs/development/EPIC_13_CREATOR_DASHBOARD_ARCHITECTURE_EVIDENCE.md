# Epic 13 Creator Dashboard Architecture Evidence

## 1. Scope

This package records final validation for the approved Epic 13 Creator
Dashboard architecture and implementation. It does not grant final approval.
Creator Analytics, charts, arbitrary date ranges, revenue, notifications,
recommendations, AI, exports, public audience lists, and publishing redesign
remain excluded.

The backend baseline remains `49cd375eb0a0985cdb4074120131951bd7474fb6`
on `feature/creator-dashboard-architecture`. No Epic 13 commit, push, merge, tag,
or migration was created during validation.

## 2. Approved architecture summary

- One authenticated composite read: `GET /api/v1/creator/dashboard`.
- Current-user authority comes only from verified JWT claims.
- Required all-or-nothing response; no partial `200`.
- Fixed current and previous seven-complete-UTC-day periods.
- Current relationship snapshots remain distinct from period performance.
- Owner self-activity is excluded when authenticated identity is available.
- Aggregate-only performance with grouped `k=5` small-cell suppression.
- Hidden and archived owner content remains eligible; deleted content is absent.
- Exactly nine bounded read-only SQL commands, no graph loading or cache.
- `Cache-Control: private, no-store`, actor-partitioned 30/minute read limit,
  and a two-second request timeout.

The authoritative architecture and ADRs are:

- [Creator Dashboard Architecture](../architecture/CREATOR_DASHBOARD_ARCHITECTURE.md)
- [API Strategy](../architecture/adr/ADR_CREATOR_DASHBOARD_API_STRATEGY.md)
- [Metrics and Privacy](../architecture/adr/ADR_CREATOR_DASHBOARD_METRICS_PRIVACY.md)
- [Caching](../architecture/adr/ADR_CREATOR_DASHBOARD_CACHING.md)

## 3. Endpoint and response contract

Runtime OpenAPI and HTTP integration tests prove:

- bearer security is required;
- no path, query, or body parameter accepts `CreatorId` or `UserId`;
- `200` uses `CreatorDashboardResponse`;
- `401`, `403`, `429`, and `504` use `application/problem+json`;
- the response requires `generatedAt`, `period`, `creator`, `overview`,
  `performance`, `content`, `attention`, and `capabilities`;
- no response-version field is present because the approved contract defines
  none;
- recent Story, draft, and Episode lists are limited to five each and attention
  to ten;
- no Analytics, viewer-list, liker-list, or follower-list endpoint was added.

Frontend parsing and the real browser proof use the same serialized enum names,
nullable suppression values, ISO timestamps, and section names.

## 4. Metric semantics

`generatedAt` is the UTC generation instant. It does not move aggregation
boundaries within the day. Current performance covers `[today UTC - 7 days,
today UTC)` and previous performance covers the immediately preceding seven
complete UTC days.

Qualified views and completion use accepted `engagement_sessions` state.
Unqualified sessions do not contribute. Unique viewers use the existing
authenticated user or protected anonymous digest identity within each period.
Accepted active seconds use accepted session totals, with boundary corrections
from accepted activity facts. NOVEL, COMIC, and VIDEO completion remains the
existing Engagement Foundation result; the Dashboard does not fabricate a new
completion rule.

Like, Bookmark, and follower counts are current relational snapshots. They are
not labeled as seven-day metrics. Hidden and archived eligible content retains
historical performance; deleted Story/Episode data is excluded.

## 5. Privacy and suppression

Only aggregates are returned. No viewer, session, digest, IP, liker, follower,
reporter, moderator, or activity identity appears in the response.

- zero unique qualified viewers returns exact zero and `NO_ACTIVITY`;
- one through four viewers suppress the complete comparison group;
- five or more viewers reveal eligible values;
- suppressed numeric values and all deltas are `null`, never zero;
- current and previous periods are suppressed together if either period is a
  small cell, preventing differencing;
- exact Social and Bookmark snapshots remain available as approved.

Anonymous owner activity may remain because identifying it as the owner would
require prohibited fingerprinting. This is a documented limitation, not a
claim that anonymous activity is attributable.

## 6. Moderation behavior

Owner-visible hidden Stories and Episodes carry a structured hidden marker and
no public action. Archived content remains owner-visible. Deleted content is
absent from counts, lists, performance, and attention. A hidden CreatorProfile
can use the private Dashboard, receives hidden profile status, and has no public
profile capability.

The contract exposes no moderation note, moderator identity, reporter identity,
report record, or internal audit detail.

## 7. Owner isolation

PostgreSQL integration, clean-database Release, and browser tests prove that
Creator A cannot receive Creator B Stories, Episodes, engagement, Likes,
Bookmarks, or followers. Sequential reads by different actors share no static
or cached Dashboard state. Privacy unlink and account-deletion ordering remain
compatible with snapshot queries.

## 8. Query count

A complete eligible response executes exactly nine SQL commands:

1. creator identity and relationship snapshots;
2. Story counts;
3. Episode counts;
4. recent Stories;
5. recent drafts;
6. recent Episodes;
7. attention candidates;
8. qualified sessions, unique viewers, and completion;
9. accepted active seconds.

Command interception proves the same count before and after adding volume.
Serialization executes no additional command. No `Include`, lazy loading,
graph loading, unbounded list, partial response, cache, table, or materialized
view was introduced.

## 9. Performance proof

The final validation reran the opt-in 100% deterministic fixture on disposable
PostgreSQL 16:

| Data | Count |
|---|---:|
| Stories | 1,000 |
| Episodes | 20,000 |
| Engagement sessions | 1,000,000 |
| Activity facts | 3,000,000 |
| Daily viewer facts | 750,000 |
| Likes + Bookmarks + Follows | 200,000 |

Fresh measurements from 29 July 2026:

| Measurement | Result | Target |
|---|---:|---:|
| Seed | 112.87 s | bounded setup |
| Cold p50 | 238.79 ms | evidence only |
| Cold p95 / max | 514.31 ms | `< 900 ms` |
| Warm p50 | 218.85 ms | `< 250 ms` |
| Warm p95 | 222.86 ms | `< 500 ms` |
| Warm max | 230.68 ms | `< 2 s` |
| Response | 9,528 bytes | `<= 64 KiB` |
| Commands | 9 | `<= 12` |

`EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)` was rerun for all nine groups. The
largest groups were qualified-session aggregation at 118.33 ms and active-time
aggregation at 97.67 ms. There was no sequential scan of the
three-million-row activity-fact table, no row explosion, and all recent lists
remained bounded. The measured prior proposed engagement-session index did not
provide material end-to-end benefit, so no speculative index or migration was
added.

## 10. OpenAPI

`CreatorDashboardIntegrationTests.OpenApiDefinesParameterlessOwnerScopedDashboardAndProblemResponses`
passed in the focused run and both full runs. It reads the generated runtime
document rather than a hand-authored schema.

## 11. Clean-database Release proof

`SocialCleanDatabaseReleaseTests.EmptyDatabaseSupportsReleaseApiSocialLifecycleAndModerationRetention`
passed against a fresh disposable PostgreSQL 16 database. The proof:

- verifies zero applied migrations, applies all migrations from zero, and
  confirms no pending migration;
- starts the actual Release API DLL and obtains repeated health `200`;
- seeds two creators, mixed content and lifecycle states, current/previous
  engagement, and relationship snapshots;
- verifies owner isolation, hidden/archived/deleted behavior, `4 -> 5`
  suppression disclosure, `private, no-store`, rate limiting, and smoke;
- stops the API and removes the disposable container.

The long-lived development database connection is never supplied to this proof.

## 12. Backend test totals

- Release solution build: PASS, 0 warnings, 0 errors.
- Focused Creator Dashboard: 25/25 PASS, 0 failed, 0 skipped.
- Clean-database Release proof: 1/1 PASS.
- Full target-scale performance/plan proof: 1/1 PASS at 100% scale.
- First full API suite: 169/169 PASS, 0 failed, 0 skipped.
- Second consecutive full API suite: 169/169 PASS, 0 failed, 0 skipped.
- NuGet vulnerable-package scan: zero vulnerable packages in all five projects.

## 13. Security findings

No Critical, High, Medium, or Low defect was found.

Informational observations:

- `Retry-After` is present and valid at the API boundary. It is not
  CORS-exposed to browser JavaScript, so the UI uses generic retry-later copy;
  no private data or correctness guarantee depends on reading that header.
- Anonymous owner self-view exclusion is intentionally unavailable without
  fingerprinting.

Verified controls include authentication, JWT-derived authority, owner
predicates, parameterized EF interpolated SQL, aggregate-only output, grouped
suppression, actor-keyed rate limits, bounded execution, cancellation, 504
all-or-nothing behavior, no shared cache, and no sensitive payload logging.

## 14. Limitations

- No standalone public Creator Profile read API exists.
- Anonymous activity cannot be recognized as owner activity.
- Attention uses current domain facts only; it does not infer publishing
  cadence, failed publishing, scheduled publishing, or AI advice.
- Creator Analytics and Story/Episode metric drill-down remain Epic 16.

## 15. Remaining risks

- Production-scale latency should continue to be monitored because data
  distribution and concurrent load can differ from the deterministic fixture.
- A future Analytics design must not extend this bounded endpoint with
  arbitrary ranges or identities.
- A future public Creator Profile contract must be reviewed independently.

None of these is a blocker for independent Epic 13 architecture review.

## 16. Independent-review checklist

- [x] Architecture and ADRs agree with runtime behavior.
- [x] JWT is the only caller authority.
- [x] Runtime contract and frontend typed contract agree.
- [x] UTC period and metric semantics are deterministic.
- [x] `k=5` suppression and zero behavior are proven.
- [x] Hidden, archived, deleted, and owner-isolation behavior are proven.
- [x] Nine-command and full-scale performance targets are proven.
- [x] Runtime OpenAPI and Problem Details are proven.
- [x] Clean-database Release proof passes.
- [x] Full backend suite passes twice.
- [x] Vulnerability scan is clean.
- [x] No migration, normal commit, push, merge, or tag was created.
- [x] Independent architecture review passed.
