# NovelVerse Engagement Engine Architecture

## Status and scope

Epic 12A is documentation-only. It proposes the Epic 12B measurement foundation
and does not add code, endpoints, migrations, counters, UI, queues, caches, or
external analytics systems.

Selected direction: server-validated session/activity facts with transactional,
rebuildable daily aggregates in PostgreSQL. See
`adr/ADR_ENGAGEMENT_FACTS_AND_AGGREGATION_STRATEGY.md`,
`ENGAGEMENT_DATA_MODEL_DRAFT.md`, and
`ENGAGEMENT_PRIVACY_AND_RETENTION.md`.

## Current-system observations

### Public reader flows

- `GET /api/v1/stories` returns only published, public, non-deleted,
  moderation-visible Stories with at least one qualifying Episode. A returned
  card is API exposure, not proof that a viewport displayed it.
- Story detail is a direct public request by creator/story slug. Published
  unlisted detail remains directly accessible; hidden or missing content uses
  generic 404 behavior.
- Story Detail loads Story and Episode list concurrently. It has no engagement
  call today. Authenticated users may bookmark; anonymous users are directed to
  login for that reader-state action.
- NOVEL, COMIC, and VIDEO routes load the type-specific public representation
  plus Story metadata. Once loaded they call authenticated reading-progress
  upsert. Tracking failure is swallowed so content remains readable.
- NOVEL renders typed content blocks. COMIC renders ordered image pages. VIDEO
  embeds YouTube using `youtube-nocookie.com`; the current app does not consume
  reliable provider playback events.
- A successful route load currently records no anonymous state and proves no
  minimum active time, scroll/page movement, or playback.

### Authenticated reader state

- `story_bookmarks` is unique per User/Story. Add and remove are idempotent
  reader choices and remain authoritative bookmark truth.
- `reading_progress` is unique per User/Story and stores the latest Episode and
  access timestamp. It drives Library/Home Continue Reading.
- Reader progress resolves User exclusively from JWT and accepts Story/Episode
  identifiers only. It rejects inaccessible content and never writes for
  anonymous users.
- React Strict Mode duplicate progress calls are suppressed for five seconds,
  but this is UX/request control, not durable engagement idempotency.
- Moderation retains bookmark/progress rows. Library returns a generic
  unavailable item for hidden Stories; Continue Reading omits inaccessible
  targets.

### Lifecycle and identity

- Story/Episode publication, archive, restore, delete, and moderation transitions
  touch canonical timestamps. Episode lifecycle also touches owning
  `Story.updated_at`.
- Moderation state is independent of publication/deletion and public queries
  filter both Story and Episode visibility.
- JWT access/refresh behavior is centralized in the typed frontend API client.
  JWT `UserId` and role claims are server verified. The browser currently stores
  auth tokens in localStorage; engagement must not create a second auth path.
- Browser E2E creates per-run identities and real published NOVEL/COMIC/VIDEO
  fixtures through Development-only APIs, then verifies persistence and no mock
  fallback.

### Natural signal points

| Signal point | What it proves | What it does not prove |
|---|---|---|
| Discovery response | Story was eligible and returned by API | Card entered viewport or was noticed |
| Story-detail render | Story data rendered in a visible document | Meaningful reading or intent beyond open |
| Type-specific content render | Public Episode representation loaded | Active consumption, completion, or unique person |
| Scroll/page/player evidence | Bounded progress occurred | Trustworthy elapsed time without server checks |
| Visibility-aware heartbeat | Page stayed active for a bounded interval | Human identity or full attention |
| Bookmark mutation | Authenticated user intentionally saved/removed Story | A view, anonymous action, or permanent preference |
| Reading-progress upsert | Authenticated resume destination changed | Meaningful view, time, or completion |

## Vocabulary

### Story Impression

Two concepts must remain separate:

- **API result exposure:** a Story was returned in a discovery page.
- **Viewport impression:** a card crossed a defined visibility threshold.

Epic 12B should collect neither. Result exposure would overcount off-screen
cards, while viewport collection needs IntersectionObserver thresholds,
deduplication, consent review, and a ranking use case. Impression instrumentation
is deferred until a concrete recommendation/search experiment needs it.

### Story Detail View

Count when a successful, currently accessible Story-detail response has rendered
while `document.visibilityState === "visible"` and the client starts a server
session. Count at most one view for the same viewer/Story in a 30-minute
deduplication window. Daily unique is a separate UTC-date fact.

No minimum dwell time is required because the metric means "opened detail", not
"read Story." Prefetch, server rendering, failed render, hidden content, and
background-tab requests do not count.

### Episode View

Count when the type-specific public content representation successfully renders
in a visible document and a server Episode session starts. Count at most once
per viewer/Episode per 30 minutes. Route navigation, refresh, and network retry
reuse or resolve to the current server session.

### Qualified Episode View

A separate metric requiring:

- at least 30 server-accepted active seconds;
- valid progress evidence for the Story type;
- content still eligible;
- no replayed fact.

NOVEL requires non-zero validated content progress. COMIC requires at least two
pages or 10% page coverage (one page for a one-page Episode). VIDEO requires
actual provider playback evidence; visible iframe time alone is not watch time.

### Unique Viewer

An exact viewer/target/metric uniqueness fact for a UTC calendar day. Authenticated
identity uses verified UserId. Anonymous identity uses a keyed digest of a
short-lived first-party random subject. Authenticated and anonymous histories
are not merged. Cross-device anonymous identity is intentionally unknown.

### Reading Session

A server-owned Story-detail or Episode interval:

- starts after successful visible render;
- continues through accepted visible/non-idle activities and Episode route
  navigation only within the same target session;
- becomes inactive after two minutes without accepted activity;
- ends best-effort on navigation/logout/visibility close or server expiry;
- browser crash/close may lose the end request, so expiry is authoritative;
- navigating to another Episode starts a new Episode session.

### Active Read Time

Accepted active time, not wall-clock duration. The browser submits bounded
increments only while visible and non-idle. The server accepts the minimum of
the claimed increment, 35 seconds, and server-observed elapsed time plus five
seconds. Background, idle, duplicated, late, or post-concealment increments add
nothing. For VIDEO, page-active time and provider playback time are distinct;
only provider playback may later be called watch time.

The contract keeps these concepts explicitly separate:

- route load is not a qualified view;
- elapsed wall-clock time is not accepted active time;
- progress is not completion;
- raw session facts are not derived aggregates;
- bookmark truth is not duplicated as tracking events.

### Completion

Completion is an irreversible timestamped fact within a viewer/Episode
uniqueness window plus the session's highest progress. Re-reading creates new
sessions and time/views but does not create another daily unique completion.
Product-level "ever completed" for an authenticated user is a future derived
question, not a field in reading progress.

- NOVEL: final published block reached, validated progress >=95%, active time
  >=30 seconds.
- COMIC: final page reached, coverage >=95% against captured page revision,
  active time >=20 seconds.
- VIDEO: known duration plus provider playback >=90% or verified ended event,
  and >=30 playback seconds. Otherwise completion is unknown, never assumed.

Page/content mutations do not revoke historical completion. A new session uses
the new content revision and current page/block count.

### Bookmark, Like, and Follow

Bookmark is existing authenticated reader state and may be an aggregate input,
but it must not be duplicated as telemetry. Like and Creator Follow are
user-visible social aggregates, not measurement facts. Both move to a proposed
Epic 12C Social Engagement.

## Epic 12B recommended scope

Include:

- Story-detail session/view;
- Episode session/view for NOVEL, COMIC, VIDEO;
- qualified Episode view when evidence supports it;
- visibility/idle-aware accepted active time;
- type-specific progress and completion;
- daily unique-viewer facts;
- transactional daily Story/Episode aggregates;
- bookmark aggregate sourced from existing bookmark rows;
- privacy retention jobs, rate limiting, OpenAPI, PostgreSQL integration, and
  real browser validation.

Exclude:

- discovery impressions;
- Likes and Creator Follows;
- public count UI or public metrics API;
- creator dashboard UI;
- Popular, Trending, recommendations, or formulas;
- notification triggers;
- raw event feed;
- cross-device anonymous tracking;
- bot detection beyond practical limits;
- Redis, queues, outbox workers, Kafka, or external analytics.

## Ingestion contract proposal

### Start

`POST /api/v1/engagement/sessions`

Authentication is optional. A valid Bearer token always selects User identity;
otherwise the protected anonymous cookie is issued/read. Request:

```json
{
  "targetType": "STORY_DETAIL",
  "storyId": "uuid",
  "episodeId": null
}
```

For an Episode, `targetType` is `EPISODE` and `episodeId` is required. Story
type, ownership, visibility, content revision, viewer, and timestamps are
server-derived. Header `Idempotency-Key` is a required UUID generated by the
client and retained in sessionStorage for the target route.

Response (`201` first acceptance, `200` replay/current dedup session):

```json
{
  "sessionId": "uuid",
  "state": "ACTIVE",
  "countedView": true,
  "countedDailyUnique": true,
  "heartbeatIntervalSeconds": 30,
  "maximumActiveIncrementSeconds": 35,
  "expiresAt": "server timestamp"
}
```

The response does not expose viewer keys or current public counts.

### Activity

`POST /api/v1/engagement/sessions/{sessionId}/activity`

```json
{
  "sequence": 3,
  "activeSeconds": 30,
  "progressBasisPoints": 4200,
  "evidence": {
    "kind": "NOVEL_SCROLL",
    "position": 8
  }
}
```

Each activity has a new UUID `Idempotency-Key`. The server validates session
viewer binding, monotonic sequence/progress, content revision, evidence kind,
elapsed time, visibility eligibility, and limits. Response:

```json
{
  "acceptedActiveSeconds": 30,
  "totalAcceptedActiveSeconds": 90,
  "highestProgressBasisPoints": 4200,
  "qualifiedAt": "server timestamp or null",
  "completedAt": null,
  "state": "ACTIVE"
}
```

Identical replay returns the recorded response. Same key/different payload,
sequence reuse with different evidence, terminal session, or impossible
concurrent state returns 409. Malformed progress returns validation 400.
Inaccessible/unpublished/hidden target returns generic 404 and ends the session.

### End

`POST /api/v1/engagement/sessions/{sessionId}/end`

Idempotent, best effort, with an idempotency key and no client timestamp/total.
It may include one final bounded activity evidence payload. Missing end requests
are normal; server expiry closes inactive sessions.

### Query surface

Epic 12B exposes no public counts and no raw-event query. At most, add an
author-owned aggregate endpoint only if required to validate the product
contract:

`GET /api/v1/creator/stories/{storyId}/engagement?from=...&to=...&grain=DAY`

It must enforce JWT ownership server-side, allow-list grain/range, cap the date
window, suppress small segments, and return aggregate daily values only.
Prefer deferring even this endpoint until a creator analytics Epic has UI and
privacy requirements.

All endpoints use existing Problem Details and OpenAPI security declarations:
400 validation, 401 only when an authenticated-only future query requires it,
403 ownership/policy, generic 404 content concealment, 409 replay/state
conflict, and 429 rate limit with `Retry-After`.

## Session sequence

```mermaid
sequenceDiagram
    participant R as Reader
    participant W as Web reader
    participant A as Engagement API
    participant P as PostgreSQL

    R->>W: Open public Episode
    W->>A: Load public content
    A-->>W: Eligible content
    W->>A: Start session + Idempotency-Key
    A->>P: Validate target/viewer; insert session, daily viewer, rollup
    P-->>A: Commit
    A-->>W: Session policy
    loop Visible and active every 30s
        W->>A: Activity + new Idempotency-Key
        A->>P: Cap time; validate evidence; insert fact; update rollup
        P-->>A: Commit or deterministic replay
        A-->>W: Accepted summary
    end
    W-->>A: Best-effort final activity/end
```

### Moderation during a session

```mermaid
sequenceDiagram
    participant M as Moderator
    participant DB as PostgreSQL
    participant W as Reader
    participant A as Engagement API

    M->>DB: Hide Story/Episode + audit (one transaction)
    W->>A: Next activity
    A->>DB: Re-evaluate public eligibility
    DB-->>A: Hidden
    A->>DB: Mark session CONTENT_UNAVAILABLE; accept no increment
    A-->>W: Generic 404 Problem Details
    Note over W: Reading UI already handles content availability; tracking failure itself never blocks rendering
```

## Idempotency, concurrency, and authority

| Concern | Authority/control |
|---|---|
| Event identity | Client UUID, uniqueness and canonical request hash enforced by server/database |
| Viewer identity | JWT UserId or server-protected anonymous subject |
| Timestamps/date buckets | Server only |
| Active-time total | Sum of server-capped accepted facts |
| Progress | Client evidence, bounded/monotonic and validated against server content revision |
| Completion | Server rule from accepted time and evidence |
| Duplicate session/reload | Idempotency replay plus 30-minute viewer/target dedup window |
| Multiple tabs | Daily uniqueness plus one recent active lease; overlapping active-time is not blindly summed |
| Concurrent heartbeats | Session row concurrency/version and `(session, sequence)` uniqueness |
| Offline retry | Allowed within session expiry with original fact ID; stale elapsed time is not awarded |
| Frontend clock | Ignored for counts and elapsed time |

The application locks/reloads session state in a short transaction. A second tab
may supersede an inactive session. If truly concurrent, only one fact advances a
given sequence/version. Unique views remain exact even if two tabs start.

## Heartbeat and lifecycle behavior

- Interval: 30 seconds; tests use an injected scheduler, not real waits.
- Visibility: pause immediately when hidden; flush at most the locally
  accumulated bounded interval on `visibilitychange`.
- Idle: stop after 60 seconds without input/scroll/page/player activity; the
  server expires the session after two minutes without accepted activity.
- Navigation: flush/end best effort, abort timers, then create a new target
  session.
- Beacon: optional only for the final bounded end payload. Ordinary fetch is
  primary because it returns acceptance and handles auth refresh.
- Refresh: reuse route `Idempotency-Key` from sessionStorage and accept the
  existing session where valid.
- Browser close/crash: final signal may be lost; accepted facts remain correct.
- User switch: end current session and start a new server identity; never mutate
  the viewer on an existing session.
- API failure: retain bounded unsent fact IDs briefly in memory/sessionStorage
  and retry with backoff while session is valid. Reading remains available.

## Aggregate use and future rankings

Epic 13 can derive candidate inputs without a schema rewrite:

- qualified views and qualified daily uniques;
- Episode/Story daily unique viewers;
- accepted active time;
- completion counts and rates with explicit denominators;
- Story-detail to Episode-start conversion;
- bookmark count/rate from bookmark truth;
- recency from existing publication/update timestamps.

Raw views are provisional. Qualified views and capped time are more trusted but
not fraud-proof. Bookmark rate is meaningful only with an explicit denominator.
Moderation/report penalties require a separate policy and must not rewrite
facts. No single popularity score is stored as truth.

## Creator analytics readiness

Within the 90-day viewer-fact window the model can answer:

- daily unique Story openers and Episode starters;
- qualified and completed readers;
- progress buckets/drop-off using coarse accepted evidence;
- average accepted active time;
- returning authenticated or anonymous subjects within their valid window;
- bookmark conversion using current/bookmark snapshots;
- comparisons by StoryType and day/week/month.

It cannot identify a person to a creator, guarantee attention, deduplicate
anonymous people across devices/rotation, or reconstruct exact uniques after
viewer facts expire. Coarse progress buckets are preferable to retaining every
scroll coordinate.

## Abuse and trust model

Metric classes:

- **raw/provisional:** accepted Story/Episode session starts;
- **qualified:** bounded time plus valid progress/player evidence;
- **trusted for product input:** daily unique qualified facts after elementary
  rate/consistency checks;
- **derived:** daily aggregates and rates.

MVP protections:

- session start: 30/minute/viewer and coarse 120/minute/IP;
- activity: expected two/minute/session, burst six/minute/session, coarse
  240/minute/IP;
- maximum five active Episode sessions/viewer and one active lease per target;
- server elapsed-time cap and monotonic progress;
- creator self-views retained as raw but excluded or separately labeled for
  future ranking/creator analytics;
- invalid/replayed activity does not increment;
- many anonymous IDs/accounts remain a known limitation;
- no fingerprinting or advanced bot judgment.

Rate-limit storage is process-local initially and can use ASP.NET rate limiting.
Raw IP is not copied to engagement storage. A multi-instance deployment should
move coarse limits to the gateway or a reviewed distributed limiter; Redis is
not selected merely as a counter store.

## PostgreSQL and operational design

- Typed columns and B-tree indexes first.
- No PostgreSQL extension.
- No table partitioning at current scale.
- Activity retention uses `received_at`; benchmark B-tree deletion and BRIN
  scans after real volume exists.
- Add monthly range partitioning only after sustained >=1 million facts/day,
  >=50 GB activity table, or retention/vacuum objectives are missed.
- Instrument accepted/rejected/replayed facts, transaction duration, lock wait,
  rate-limit outcomes, retention lag, rollup reconciliation, and session expiry.
- Do not log viewer digests, raw payloads, JWTs, cookies, IP copies, progress
  trails, or target titles.

Estimated at 1,000 daily readers, 1.5 twelve-minute Episode sessions, and
30-second activity: 1,500 sessions and 36,000 activity facts/day. At 100,000
readers: 150,000 sessions and 3.6 million facts/day. At an assumed 350 bytes
including indexes, a 30-day activity window is about 0.38 GB and 37.8 GB
respectively. Epic 12B must measure actual row/index size and `EXPLAIN (ANALYZE,
BUFFERS)` plans; these estimates are not capacity promises.

Local read-only measurements on 2026-07-28 confirm the current scale is far
below a partitioning or external-pipeline threshold: Stories total 192 kB,
Episodes 304 kB, reading progress 88 kB, and bookmarks 72 kB including indexes.
With 25 bookmark rows present after deterministic fixtures, a grouped bookmark
count used a one-page sequential scan, 40 kB hash aggregate, and completed in
0.092 ms. That plan is appropriate for the tiny data set and is not evidence
that a new bookmark aggregate table is needed. Epic 12B must repeat plans with
representative generated scale before adding any aggregate-specific index.

## Caching

Epic 12B adds no runtime cache. Future public aggregate counts could use short
HTTP caching keyed by Story/Episode and aggregate version, but public counts are
deferred. Creator analytics are private and must use private/no-store responses
unless an authenticated per-owner cache is proven safe. Popular/Trending
candidate lists may later tolerate minutes of staleness and CDN/cache
invalidation on moderation. Redis is not needed for authoritative counters.

## Failure modes

| Failure | Behavior |
|---|---|
| Session/activity write fails | Content remains readable; client retries bounded idempotent request |
| Duplicate request | Return prior result without increment |
| Key reused with different payload | 409 Problem Details |
| Anonymous cookie expires | New anonymous subject/session; no history merge |
| Content hidden/unpublished/deleted | Generic 404, session unavailable, no new facts |
| Logout mid-session | Best-effort end; new session resolves new identity |
| Browser closes | Session expires; no invented final time |
| Malformed/excess progress | 400; no fact/aggregate change |
| Client clock skew | Ignored |
| Aggregate update fails | Whole transaction rolls back |
| Future worker outage | Outbox retains work; ingestion policy/lag alert defined before async cutover |
| Retention job fails | Alert and retry; never block reading |

## Security review

- IDOR: session activity verifies the caller's JWT UserId or anonymous-cookie
  digest matches session ownership.
- Forged User/content ownership: request has no UserId/creator field; target and
  author are loaded server-side.
- Forged time/progress: timestamps are server-only; active time/progress are
  capped and type/content-revision validated.
- Replay: UUID fact keys, request hashes, sequence uniqueness, and session
  concurrency.
- Anonymous theft: HttpOnly encrypted cookie, TLS, same-site/origin controls,
  short life, no account authority.
- CSRF/cross-origin: exact CORS allow-list, credentialed first-party requests,
  Origin validation, JSON/custom header; Bearer auth remains shared.
- Analytics authorization: creator queries resolve owner from JWT and conceal
  other creators' targets.
- Hidden metadata: generic 404 and current eligibility joins.
- Dynamic grouping: allow-listed grain/metrics/date ranges only.
- Denial of service: request-size caps, per-session/viewer/IP rate limits,
  bounded active sessions, no arbitrary payload.

## Epic 12B test strategy

### Backend

- anonymous cookie issue/replay/expiry and authenticated User sessions;
- JWT identity precedence and no client UserId;
- start/activity/end idempotency and same-key mismatch;
- refresh, concurrent start, duplicate/concurrent/out-of-order activities;
- active-time caps, server elapsed checks, progress bounds/revisions;
- NOVEL, COMIC, and VIDEO qualification/completion including unknown video;
- hidden, unlisted/private, unpublished, archived, deleted targets;
- moderation during active session and restoration;
- reader-state independence and bookmark-source aggregate;
- transactional fact/daily aggregate atomicity and rebuild reconciliation;
- privacy export/erasure and retention jobs;
- owner analytics authorization and small-cell behavior if endpoint is added;
- rate limits and 429 contract;
- clean migration, rollback review, PostgreSQL constraints/indexes/query plans;
- OpenAPI enum, cookie, security, Problem Details, and 429 documentation.

### Frontend

- visible route start after successful render, not prefetch;
- timer injection, 30-second scheduling, visibility/idle pause;
- route cleanup, final flush, refresh key reuse, retry/backoff;
- anonymous credential behavior and login/logout transition without merge;
- NOVEL scroll/block, COMIC page/revision, supported/unsupported VIDEO evidence;
- duplicate React effects;
- tracking failure never hides or blocks reader content;
- no mock fallback and no user-facing telemetry error.

### Browser E2E

- anonymous Story/Episode sessions and cookie rotation fixture;
- authenticated Episode and JWT identity;
- refresh deduplication and multiple Episodes;
- deterministic time scheduler or server test clock for qualification/completion;
- NOVEL/COMIC/VIDEO rules and VIDEO unknown case;
- hide content mid-session stops activity with no metadata leak;
- login transition does not merge;
- existing Library, Bookmark, Progress, Continue Reading, readers, moderation,
  and authoring regressions;
- no screenshots, traces, tokens, or fixture media tracked.

## Implementation phases

1. Migration and domain/application contracts with clean PostgreSQL tests.
2. Session start, anonymous cookie, identity, idempotency, and rate limits.
3. Episode activity facts, qualification/completion rules, and transactional
   daily aggregates.
4. Frontend tracker integrated after successful type-specific render.
5. Retention/privacy jobs and reconciliation tooling.
6. OpenAPI, smoke, real E2E, scale/query-plan measurements.
7. Architecture/security/privacy review before any creator query or public UI.

## Open risks

- Production domain topology may complicate `SameSite` cookie/CORS behavior.
- YouTube/provider event availability and policy can change; unknown must remain
  explicit.
- Small-cell threshold and consent classification require product/privacy input.
- Synchronous aggregate contention must be measured on high-traffic targets.
- Exact erasure effects on historical unique aggregates require an approved
  policy.
- Process-local rate limiting is not globally exact after horizontal scaling.
- Bots with many identities remain outside MVP control.
