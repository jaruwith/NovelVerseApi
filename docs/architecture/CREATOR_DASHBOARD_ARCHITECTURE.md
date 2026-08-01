# Creator Dashboard Architecture

## Status and scope

- Status: Approved for Epic 13 implementation
- Date: 2026-07-29
- Baseline: `v1.0.0-alpha.2`
- Backend baseline: `49cd375eb0a0985cdb4074120131951bd7474fb6`
- Frontend baseline: `94c16b5b59b184598c288f034332e02521d1c1c2`

Epic 13 creates a private, owner-scoped operational overview. It answers what
the authenticated creator owns, what needs attention, what changed recently,
how eligible published content performed over a fixed recent period, and which
existing action the creator can take next. It does not create a general
analytics warehouse, a notification center, a recommendation system, a revenue
surface, or a new publishing workflow.

The API, metric/privacy, and cache decisions are recorded in:

- [ADR: Creator Dashboard API Strategy](adr/ADR_CREATOR_DASHBOARD_API_STRATEGY.md)
- [ADR: Creator Dashboard Metrics and Privacy](adr/ADR_CREATOR_DASHBOARD_METRICS_PRIVACY.md)
- [ADR: Creator Dashboard Caching](adr/ADR_CREATOR_DASHBOARD_CACHING.md)
- [Creator Dashboard Frontend Contract](../../../novelverse/docs/architecture/CREATOR_DASHBOARD_FRONTEND_CONTRACT.md)

## Discovered implementation map

The design is based on inspected behavior rather than filenames.

### Identity and creator ownership

- `NovelVerse.Domain/Entities/User.cs` owns account status and role. A new user
  starts `PendingLegalAcceptance`; activation changes it to `Active`.
- `NovelVerse.Domain/Entities/UserProfile.cs` is the current CreatorProfile
  record. `UserId` is unique, `CreatorSlug` is optional and unique when present,
  and public moderation visibility is independent of account status.
- `NovelVerse.Application/Features/Identity/Services/UserService.cs` updates the
  current user's display name and creator slug.
- `NovelVerse.Api/Controllers/UsersController.cs` exposes current-user identity
  through the existing JWT-derived user boundary.
- `NovelVerse.Infrastructure/Configurations/IdentityConfigurations.cs` provides
  unique indexes for `UserProfile.UserId` and non-null `CreatorSlug`.

There is no separate creator role. An active user with a complete profile
(`DisplayName` and `CreatorSlug`) is eligible for creator tools. A hidden
CreatorProfile is still owned and manageable, but has no public-profile
capability while hidden.

### Story and Episode ownership

- `NovelVerse.Domain/Entities/Story.cs` stores `CreatorUserId`, `StoryType`,
  `Draft|Published|Archived|Deleted`, `Public|Unlisted`, timestamps, and a
  separate `ModerationVisibility`.
- `NovelVerse.Domain/Entities/Episode.cs` belongs to a Story and has the same
  lifecycle and visibility separation. NOVEL, COMIC, and VIDEO publication
  readiness is enforced from existing content, page, or video state.
- `NovelVerse.Application/Features/Story/Services/StoryService.cs` and
  `NovelVerse.Application/Features/Episode/Services/EpisodeService.cs` enforce
  creator ownership and lifecycle rules.
- `NovelVerse.Api/Controllers/CreatorStoriesController.cs` and
  `NovelVerse.Api/Controllers/CreatorEpisodesController.cs` are the existing
  creator management HTTP boundaries.
- `NovelVerse.Infrastructure/Queries/StoryQuery.cs` already uses
  `AsNoTracking`, creator filtering, deterministic `UpdatedAt` ordering, bounded
  pagination, and projection DTOs.
- `NovelVerse.Infrastructure/Queries/EpisodeQuery.cs` already uses Story
  ownership, deterministic ordering, and bounded pagination.

The domain has no `ONGOING`, `COMPLETED`, scheduled, review-required,
publish-failed, or publish-pending state. Epic 13 must not present those as
authoritative facts.

### Engagement, reader state, Social, and moderation

- `EngagementSession`, `EngagementActivityFact`, `EngagementDailyViewer`,
  `StoryEngagementDaily`, and `EpisodeEngagementDaily` contain server-timestamped
  view, qualification, active-time, completion, and daily-uniqueness evidence.
- `StoryBookmark` is the current relational bookmark truth.
- `StoryLike` is unique per User/Story, and `CreatorFollow` is unique per
  follower/CreatorProfile.
- `ModerationReport` and `ModerationAudit` are moderator workflow records.
  Stories, Episodes, and UserProfiles independently carry current
  `Visible|Hidden` moderation state.
- The current public engagement boundary accepts only eligible published,
  public, non-deleted, moderation-visible content. Concealment stops subsequent
  engagement without deleting historical facts.
- `NovelVerse.Application/Features/Analytics` contains a registered but empty
  `IAnalyticsService` and `AnalyticsService`; there is no Analytics controller
  or production analytics endpoint.

Existing architecture documents remain authoritative for metric vocabulary:

- [Engagement Engine Architecture](ENGAGEMENT_ENGINE_ARCHITECTURE.md)
- [Engagement Data Model](ENGAGEMENT_DATA_MODEL_DRAFT.md)
- [Engagement Privacy and Retention](ENGAGEMENT_PRIVACY_AND_RETENTION.md)
- [Social Graph Architecture](SOCIAL_GRAPH_ARCHITECTURE.md)
- [Moderation Engine Architecture](MODERATION_ENGINE_ARCHITECTURE.md)

## Scope boundary

### Epic 13 includes

1. Creator identity, profile visibility, eligibility, and current follower
   count.
2. Current non-deleted Story and Episode counts, including type, lifecycle, and
   moderation slices.
3. Bounded recent Story, draft, and Episode lists.
4. Stable, server-derived attention reason codes using facts already supported
   by the domain.
5. Exact current Bookmark, Like, and follower relationship counts, with no
   identities.
6. A fixed seven-complete-UTC-day performance snapshot versus the preceding
   seven complete UTC days.
7. Capability flags for existing actions and frontend-owned canonical links.
8. Owner-visible hidden content without moderator notes or internal audit data.

### Epic 13 excludes

Revenue, coins, subscriptions, payouts, notifications, feeds, public ranking,
Popular/Trending, recommendations, AI advice, predictive insights, arbitrary
date ranges, charts, cohorts, retention/drop-off analysis, attribution, export,
viewer/liker/follower identity lists, comments/reviews, and publishing redesign
are excluded.

Detailed Creator Analytics remains Epic 16. Epic 16 owns arbitrary ranges,
charts, Story/Episode drill-down, cohort/retention analysis, attribution, and
export.

## Decisions

| Concern | Decision |
|---|---|
| Canonical frontend route | `/creator/dashboard`; keep real `/creator/stories`; reserve `/creator/analytics` for Epic 16 |
| API | Required composite `GET /api/v1/creator/dashboard` |
| Identity | Verified JWT UserId only; never accept UserId or CreatorProfileId |
| Period | Seven complete UTC calendar days, excluding the current UTC day, versus the prior seven |
| Visual trend | Numeric current/previous/delta values only; no chart or mini-series |
| Self activity | Exclude authenticated owner activity; unverifiable anonymous owner activity cannot be identified |
| Hidden content | Show owned hidden content and its historical aggregates; mark it; exclude deleted content |
| Small cells | Suppress the performance group when qualified unique viewers are 1–4; `k=5` |
| Current Social counts | Exact owner-only current snapshots; no identities or historical churn |
| Cache | `private, no-store`; no shared, browser, Next.js, or server result cache initially |
| Partial response | Disallowed; all required sections succeed or the request fails |
| Persistence | No new entity, dashboard table, view, materialized view, or event pipeline |
| Advanced analytics | Deferred to Epic 16 |

## API boundary

### Alternatives

| Option | Benefits | Costs | Result |
|---|---|---|---|
| One `GET /api/v1/creator/dashboard` | One authorization decision, one page request, stable bounded payload, unified observability | Application query composes several bounded database commands | Selected |
| Separate summary/content/performance endpoints | Independent refresh and failure | More latency, duplicated authorization, inconsistent snapshots, frontend orchestration | Rejected for the overview |
| Composite endpoint with selectable sections | Can reduce transfer | Section parameters increase cache/auth/test surface and create partial contracts | Rejected |

### Request

```http
GET /api/v1/creator/dashboard
Authorization: Bearer <current-user-token>
Accept: application/json
```

There is no query string, body, UserId, CreatorProfileId, date range, page size,
or section selector.

### Authentication and eligibility

- Missing or invalid authentication returns `401`.
- A non-active account returns `403` using shared Problem Details.
- An active user whose profile is incomplete receives `200` with
  `eligibility = PROFILE_INCOMPLETE`, empty content/performance, and only the
  supported profile-management capability. This is not an ownership bypass.
- A complete but moderation-hidden CreatorProfile remains eligible for private
  creator tools. Public-profile capability is false.
- Moderator role does not confer creator impersonation or cross-owner access.

### Response behavior

- All sections are required. The API does not return partial section failures.
- Bounded content lists have no pagination: `recentStories` maximum 5,
  `recentDrafts` maximum 5, `recentEpisodes` maximum 5, and `attention.items`
  maximum 10. Full management continues through existing paginated creator
  endpoints.
- Empty sections are empty arrays or zero-valued current snapshots, never
  omitted.
- All instants are RFC 3339 UTC strings. Period boundaries are UTC dates and
  end-exclusive.
- Enums use the repository's established public casing.
- `Cache-Control: private, no-store` is mandatory.

### Error contract

| Status | Meaning |
|---:|---|
| 401 | Authentication missing, invalid, or refresh ultimately failed |
| 403 | Current account is not active |
| 429 | Actor-partitioned dashboard read limit exceeded; include `Retry-After` |
| 500 | Required query group failed; no partial metric/content payload is returned |

Validation, authentication, forbidden, conflict, and unexpected errors use the
shared Problem Details mapping. The endpoint has no caller-supplied resource ID
to enumerate. Existing Story/Episode drill-down endpoints continue returning
generic `404` for missing or non-owned targets.

## Typed response contract

The names below are conceptual public JSON fields. Implementation DTOs may
follow repository naming conventions but must preserve these meanings.

```text
CreatorDashboardResponse
  generatedAt: instant
  period: DashboardPeriod
  creator: CreatorSummary
  overview: CreatorOverview
  performance: PerformanceSnapshot
  content: ContentSnapshot
  attention: AttentionSummary
  capabilities: CreatorCapabilities

DashboardPeriod
  kind: COMPLETE_UTC_DAYS
  currentStartInclusive: date
  currentEndExclusive: date
  previousStartInclusive: date
  previousEndExclusive: date
  days: 7

CreatorSummary
  creatorProfileId: uuid | null
  displayName: string
  creatorSlug: string | null
  eligibility: ELIGIBLE | PROFILE_INCOMPLETE
  profileVisibility: VISIBLE | HIDDEN
  followerCount: long

CreatorOverview
  stories: EntityCounts
  storiesByType: { novel, comic, video }
  storiesByStatus: { draft, published, archived }
  hiddenStories: long
  episodes: EntityCounts
  episodesByStatus: { draft, published, archived }
  hiddenEpisodes: long
  bookmarkCount: long
  likeCount: long

PerformanceSnapshot
  availability: AVAILABLE | NO_ACTIVITY | SUPPRESSED
  suppression: { reason: NONE | SMALL_CELL, threshold: 5 }
  qualifiedViews: MetricComparison<long>
  uniqueViewers: MetricComparison<long>
  activeReadSeconds: MetricComparison<long>
  completedSessions: MetricComparison<long>
  completionRate: MetricComparison<decimal>

MetricComparison<T>
  current: MetricValue<T>
  previous: MetricValue<T>
  absoluteChange: T | null
  percentageChange: decimal | null

MetricValue<T>
  value: T | null
  suppressed: boolean

ContentSnapshot
  recentStories: StoryDashboardItem[0..5]
  recentDrafts: StoryDashboardItem[0..5]
  recentEpisodes: EpisodeDashboardItem[0..5]

AttentionSummary
  items: AttentionItem[0..10]
  truncated: boolean

AttentionItem
  reasonCode: stable enum
  severity: INFO | WARNING | CRITICAL
  targetType: STORY | EPISODE | CREATOR_PROFILE
  targetId: uuid | null
  title: string
  action: MANAGE_PROFILE | MANAGE_STORY | ADD_EPISODE | EDIT_EPISODE

CreatorCapabilities
  canManageProfile: boolean
  canCreateStory: boolean
  canViewPublicProfile: boolean
```

`EntityCounts.total` excludes deleted rows. Hidden counts overlap lifecycle
counts rather than forming another lifecycle state. A frontend route helper
maps target/action pairs to links; the backend does not emit frontend hrefs.

`percentageChange` is a ratio, not a preformatted percentage. It is `null` when
the previous value is zero, either period is suppressed, or the underlying
metric is unavailable. The frontend must not turn `null` into zero.

## Content item semantics

`StoryDashboardItem` contains Story ID, title, slug, type, lifecycle status,
visibility, moderation visibility, updated/published timestamps, published
Episode count, and supported action flags. `EpisodeDashboardItem` additionally
contains its owner Story ID/title, episode number, content-readiness code,
lifecycle/moderation state, and updated/published timestamps.

Public-view capability is true only when the existing public eligibility rule
is satisfied: visible complete CreatorProfile; published, public, non-deleted,
moderation-visible Story; and at least one published, public, non-deleted,
moderation-visible Episode. The frontend must not reproduce this rule.

## Attention model

Attention is deterministic state, not advice. It is ordered by severity,
`UpdatedAt` descending, then target ID. The allowed Epic 13 codes are:

| Reason code | Severity | Source rule |
|---|---|---|
| `CREATOR_PROFILE_INCOMPLETE` | Critical | Active user lacks display name or creator slug |
| `CREATOR_PROFILE_HIDDEN` | Critical | Owned profile moderation visibility is Hidden |
| `STORY_HIDDEN` | Critical | Non-deleted owned Story is moderation-hidden |
| `EPISODE_HIDDEN` | Critical | Non-deleted Episode of an owned Story is moderation-hidden |
| `PUBLISHED_STORY_NO_PUBLIC_EPISODE` | Warning | Published Story has no currently eligible public Episode |
| `DRAFT_STORY_NO_EPISODE` | Info | Draft Story has no non-deleted Episode |
| `DRAFT_EPISODE_MISSING_CONTENT` | Warning | Existing type-specific publish prerequisite is not met |

Do not emit “stale Story” until a future domain distinguishes ongoing from
completed work. Do not emit under-review, failed-publish, scheduled-publish,
requires-review, or missing-media reasons unless those authoritative states are
introduced by a separate publishing architecture.

## Metric semantics

### Period

Let `D` be the current UTC date at request time.

- Current: `[D - 7 days, D)`
- Previous: `[D - 14 days, D - 7 days)`
- Today is excluded because it is incomplete.
- Both periods contain seven complete UTC calendar days.
- `generatedAt` remains the exact request-time UTC instant.

No creator timezone is persisted today. The UI may localize content timestamps,
but it labels metric periods as UTC and must not shift aggregation boundaries.

### Definitions

| Metric | Exact source and meaning |
|---|---|
| Qualified views | Count `engagement_sessions` rows for eligible Episodes whose server `qualified_at` falls in the period; qualification remains type-specific |
| Unique viewers | Distinct `(viewer_kind, user_id-or-anonymous_viewer_digest)` among those qualified `engagement_sessions` across all owned eligible Episodes |
| Active read seconds | Sum `engagement_activity_facts.accepted_active_seconds`, joined to qualified-in-period sessions, where `server_accepted_at` is in the same period |
| Completed sessions | Count qualified-in-period `engagement_sessions` whose server `completed_at` is before the same period end |
| Completion rate | Completed sessions divided by qualified views; unavailable when the denominator is zero |

Authenticated sessions with `UserId == CreatorUserId` are excluded. Anonymous
creator activity cannot be distinguished without fingerprinting and therefore
may remain. Authenticated and anonymous identities are not linked; anonymous
rotation or cross-device continuity is not claimed.

Daily rollups remain the efficient reconciliation and candidate source.
Retained session/activity/viewer facts provide the correction and distinct
identity semantics needed for owner-self exclusion and creator-wide uniqueness.
Implementation must prove plans at the target dataset. If a required metric
cannot meet the target without a reviewed index, it is deferred rather than
silently redefined.

### Inclusion

- Only current non-deleted Stories and Episodes owned by the creator are in the
  dashboard scope.
- Drafts do not generate public engagement and have no performance metric.
- Historical engagement collected while content was eligible remains visible
  to its owner after moderation concealment or archival.
- Concealed content cannot collect new public engagement.
- Deleted content and its historical engagement are excluded from the
  dashboard projection.
- Restored content resumes eligibility under existing public rules.

### Current relationship counts

Follower count is current `CreatorFollow` rows for the profile. Like and
Bookmark counts are current relationship rows for non-deleted owned Stories.
Hidden and archived owned Stories remain included; deleted Stories are
excluded. These are lifetime current-state snapshots, not period metrics or
event histories. Epic 13 does not derive Like/Follow churn because removals are
not retained as events.

## Privacy and small-cell suppression

No viewer identity, digest, IP, UserId, activity row, raw session, liker, or
follower is returned. Performance is aggregate-only.

The threshold is `k=5` distinct qualified viewers for each comparison period:

- zero viewers returns exact zeros and `NO_ACTIVITY`;
- one through four viewers returns `SUPPRESSED`;
- five or more viewers returns `AVAILABLE`;
- if either comparison period is suppressed, deltas and rates are also
  suppressed;
- the complete performance group is suppressed together to resist differencing
  between its fields.

The response returns `value = null`, `suppressed = true`, reason
`SMALL_CELL`, and threshold `5`. UI copy may say “fewer than 5 qualified
viewers” without revealing the exact cell. Exact current follower, Like, and
Bookmark counts are permitted to the owner because they are current
relationship totals, not behavioral ratios; identities and churn remain
private.

`k=5` is the initial engineering minimum because it prevents single-person and
trivial two-to-four-person cells while keeping the foundation useful to small
creators. Independent product/privacy review may raise the threshold; lowering
it requires a new reviewed decision.

This is an engineering minimization decision, not a legal compliance claim.

## Moderation semantics

| Current state | Owner dashboard behavior |
|---|---|
| Public/visible | Normal management and public action when all public eligibility rules pass |
| Draft | Visible and manageable; no public performance |
| Archived | Visible and manageable through existing restore rules; historical performance may remain |
| Hidden Story/Episode | Visible with Hidden badge and attention item; no public link; historical eligible engagement remains in owner totals |
| Hidden CreatorProfile | Dashboard remains private and usable; public-profile action disabled; profile attention shown |
| Restored | Hidden badge clears; current public eligibility is recalculated |
| Deleted | Excluded from overview, lists, attention, Social snapshots, and performance |
| Open/under-review report | Not exposed because current report workflow is moderator-only |

Moderation reason, reporter, moderator, internal note, assignment, audit actor,
and audit timeline remain restricted to moderation tools. “Hidden” is sufficient
creator-facing state. Existing service rules remain authoritative for edit,
publish, archive, and restore actions.

## Publishing dependency boundary

### Safe current facts

- creator/profile completeness and visibility;
- Story/Episode type, lifecycle, visibility, ownership, and timestamps;
- type-specific Episode content readiness already checked by publish;
- existing action capability derived from current domain transitions.

### Deferred assumptions

- ongoing versus completed Series;
- editorial review requirements;
- scheduled publishing;
- failed or queued publishing;
- required Story media beyond current validators;
- publishing cadence promises;
- appeal or moderation-review state for creators.

Epic 13 may expose only capabilities proven by current service/domain rules.
Future Series/Publishing architecture must decide lifecycle beyond
Draft/Published/Archived, scheduling, review/approval, retry/failure state,
required media, cadence, and whether published work can be considered stale.

## Application and query design

Use a dedicated application read contract such as
`ICreatorDashboardQuery.GetAsync(currentUserId, now, ct)`. Infrastructure
implements projection-only EF Core/PostgreSQL queries. A thin controller resolves
JWT identity and returns the DTO. The empty general `IAnalyticsService` must not
become a second dashboard authority; Epic 16 may redefine it later.

No domain entity is required because the dashboard is a read model. No database
transaction promises a point-in-time snapshot across all groups; `generatedAt`
describes computation time, and each group reads committed state. This
eventual-in-request consistency is acceptable for an operational overview.

Expected bounded query groups:

1. account/profile eligibility;
2. Story counts grouped by type/status/moderation;
3. Episode counts grouped by status/moderation;
4. recent Stories and drafts;
5. recent Episodes with Story projection;
6. relationship counts;
7. attention projections;
8. current and previous performance aggregates/facts.

13A must stay at no more than 9 database commands. 13B may use no more than 12
after adding performance correction/distinct queries. Commands are fixed by
section, never by Story or Episode count. No `Include` graph loading or N+1 is
allowed.

### Existing useful indexes

- unique `user_profiles(user_id)` and filtered unique creator slug;
- `stories(creator_user_id, status)`;
- Episode indexes beginning with `story_id`, including lifecycle/visibility;
- current relationship target indexes for Bookmark, Like, and Follow;
- engagement aggregate indexes `(story_id, utc_date)` and
  `(episode_id, utc_date)`;
- engagement session and daily-viewer identity/time indexes.

### Evidence-gated index proposals

Do not add these in the architecture task. Add only if PostgreSQL
`EXPLAIN (ANALYZE, BUFFERS)` proves the existing plan misses the target:

1. partial Stories `(creator_user_id, updated_at DESC, id)` where
   `deleted_at IS NULL`;
2. partial Episodes `(story_id, updated_at DESC, id)` where
   `deleted_at IS NULL`;
3. engagement sessions `(story_id, qualified_at)` where
   `qualified_at IS NOT NULL`;
4. daily viewers `(story_id, utc_date, viewer_kind, user_id,
   anonymous_viewer_digest)` for bounded distinct-owner queries;
5. activity facts `(server_accepted_at, session_id)` for fixed-period active
   time.

No dashboard snapshot table, SQL view, materialized view, permanent counter, or
new event pipeline is approved.

## Performance targets

The final response is at most 64 KiB uncompressed. Bounded list limits and a
fixed query count are contract requirements.

Production-like PostgreSQL proof dataset:

- 100 creators;
- 1,000 total Stories, with the target creator owning 300 across all types and
  lifecycle/moderation states;
- 20,000 total Episodes, with the target creator owning 6,000;
- 1,000,000 engagement sessions;
- 3,000,000 activity facts;
- 750,000 daily-viewer facts;
- 90 days of Story/Episode daily aggregates;
- 200,000 combined Bookmark, Like, and Follow rows.

Measure database-only query groups and end-to-end authenticated HTTP separately.
For 100 warm end-to-end requests after 10 warmups, target p50 under 250 ms and
p95 under 500 ms. For 10 cold-connection requests, record rather than hide
cold behavior and require p95 under 900 ms. The request has a two-second
cancellation/timeout budget. Results must include PostgreSQL version, hardware,
row counts, plans, response size, and warm/cold classification. These are
acceptance targets backed by a planned test, not current performance claims.

## Caching and consistency

- HTTP: `Cache-Control: private, no-store`; no shared CDN storage.
- Frontend: existing typed client with `cache: no-store` behavior; no mock
  fallback or Next.js static rendering.
- Server: no in-memory/distributed result cache in Epic 13.
- Identity is never part of a caller-supplied cache key.
- Refetch after Story/Episode/profile mutation, moderation transition, and
  Social mutation when the user returns to the dashboard.
- Engagement is eventually reflected on the next request; no live invalidation
  channel is introduced.

See [ADR: Creator Dashboard Caching](adr/ADR_CREATOR_DASHBOARD_CACHING.md).

## Authorization and security

- Resolve current UserId from verified JWT claims.
- Never accept creator authority from a route, query, header, or request body.
- Require active account; return onboarding state for incomplete profile.
- Filter every query by current UserId/Profile ID on the server.
- Existing drill-down endpoints recheck ownership; dashboard links do not grant
  authority.
- Moderator role does not bypass owner scope.
- Use cancellation tokens through every database command.
- Apply an actor-partitioned read limit of 30 requests/minute with no queue and
  `Retry-After`; tune only from observed usage.
- Never log JWTs, viewer keys, CreatorProfile content, metric values, or target
  titles.

### Risk classification

| Severity | Risk | Control |
|---|---|---|
| Critical | Cross-user cache/data leakage | JWT-derived owner filter, no-store, no server result cache, isolation tests |
| High | IDOR/creator impersonation | No creator ID input; ownership rechecked on drill-down |
| High | Small-cell re-identification/differencing | Aggregate-only output, grouped `k=5` suppression, no identities |
| High | Hidden-resource leakage | Owner-only endpoint; current hidden state marked; no moderator/report details |
| Medium | High-cost refresh abuse | Fixed periods/lists/query groups, actor rate limit, timeout |
| Medium | Mixed time scopes | Explicit snapshot versus period fields and UTC boundaries |
| Medium | Owner self-view inflation | Exclude authenticated owner; disclose anonymous limitation |
| Medium | Route duplication/mocks | Canonical `/creator` model and one-release migration |
| Low | Owner/moderator confusion | No moderator bypass or impersonation mode |

## Observability

Emit low-cardinality structured events/metrics:

- end-to-end dashboard duration and outcome;
- database duration per named query group;
- response size;
- rate-limit outcomes;
- suppression applied as a boolean/count, not metric values;
- cancellation and timeout counts;
- correlation/request ID already used by the API.

Do not log UserId, profile ID/slug, Story/Episode ID or title, viewer identity,
metric payload, JWT, cookie, IP copy, or suppression cell value. New custom
telemetry is limited to request/query histograms and outcome counters; no
dashboard analytics platform is introduced.

## Delivery slices

Epic 13 remains one architectural Epic with two implementation sprints. They
must converge before the feature is released; an intentionally incomplete
public dashboard contract is not merged to `main`.

### Epic 13A — Creator Dashboard Foundation

- canonical `/creator` route migration and authenticated layout;
- composite query/application/controller boundary;
- creator eligibility, overview, recent content, attention, and capabilities;
- current Social/Bookmark counts;
- legacy mock removal;
- no engagement charts or arbitrary analytics.

Complexity: medium. Main risks are route migration and capability fidelity.

### Epic 13B — Performance Snapshot

- fixed current/previous seven-day metrics;
- owner-self exclusion;
- `k=5` suppression;
- performance/reconciliation plans and target-dataset evidence;
- privacy, caching, and no-N+1 proof.

Complexity: medium-high. Main risks are distinct-identity query plans,
self-activity correction, and suppression/delta correctness.

### Epic 16 — Creator Analytics

Arbitrary ranges, charts, Story/Episode drill-down, cohorts, retention/drop-off,
attribution, export, and historical exploration remain separate.

## Validation strategy

### Backend

- unauthenticated, inactive, incomplete-profile, complete-profile, and hidden
  profile cases;
- no creator identifier in OpenAPI request;
- two-creator isolation across every section;
- empty creator and mixed NOVEL/COMIC/VIDEO creator;
- Draft/Published/Archived/Deleted and visible/hidden Story/Episode cases;
- stable attention reasons and bounded ordering/list sizes;
- exact current relational Social/Bookmark counts;
- fixed UTC-period boundaries, today exclusion, previous-period comparison;
- owner self-exclusion and anonymous limitation;
- type-specific qualification/completion semantics;
- zero, `1..4`, and `>=5` unique-viewer suppression;
- response `private, no-store`;
- bounded query count and no N+1;
- OpenAPI response/enums/Problem Details/429 headers;
- account privacy unlink/deletion compatibility;
- clean-database migration-from-zero proof with no pending migration;
- target-dataset PostgreSQL plans and HTTP latency evidence.

### Frontend

The frontend validation contract is detailed in
[Creator Dashboard Frontend Contract](../../../novelverse/docs/architecture/CREATOR_DASHBOARD_FRONTEND_CONTRACT.md).
It includes canonical routing, redirects, capability gating, loading/empty/error
states, hidden markers, suppression, responsive semantics, session invalidation,
accessibility, and no mock fallback.

### Browser and clean-database proof

Real API/PostgreSQL Browser E2E covers a creator with no content, a creator with
NOVEL/COMIC/VIDEO content, generated engagement, hidden owner-visible content,
cross-owner isolation, logout, legacy redirect, and every quick action. The
clean-database Release proof applies all migrations from zero, seeds two
creators plus content/engagement/Social state, verifies the response and
suppression, verifies owner isolation, and removes disposable resources.

## Architecture review checklist

- [x] No new schema, entity, migration, snapshot, materialized view, or pipeline.
- [x] One bounded page endpoint; no optional sections or over-fetch selector.
- [x] Snapshot and period scopes are explicit.
- [x] Aggregate-only output and grouped small-cell suppression.
- [x] No shared or cross-user cache.
- [x] Hidden owner state is distinct from public eligibility.
- [x] Legacy and real routes have one canonical migration.
- [x] No chart dependency or advanced Analytics scope.
- [x] Publishing capabilities use only existing states.
- [x] Performance targets have a reproducible proof plan.
- [x] Cross-document decisions are aligned with the ADRs and frontend contract.

## Unresolved product dependencies

No decision blocks Epic 13A/13B implementation after independent architecture
approval. The following remain explicitly outside this Epic:

- final Series/Publishing lifecycle, scheduling, review, and failure semantics;
- legal/product approval of any future threshold change or richer analytics;
- account-settings route ownership after the one-release compatibility window;
- Epic 16 metric drill-down and export contract.
