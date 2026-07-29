# Epic 12B Engagement Foundation

## Architecture and schema

Epic 12B implements the approved source records (`engagement_sessions`,
`engagement_activity_facts`, and UTC `engagement_daily_viewers`) plus synchronous
transactional Story/Episode daily rollups. Migration
`20260728080714_AddEngagementFoundation` adds those five tables with restrictive
content foreign keys, viewer-shape checks, idempotency/sequence uniqueness,
daily uniqueness, aggregate keys, and ordinary B-tree lookup/retention indexes.
No prior migration, extension, partition, public metric API, or popularity score
is introduced.

Review found PostgreSQL nullable-identity uniqueness required explicit
`NULLS NOT DISTINCT`; additive migration
`20260728083406_HardenEngagementIdentityUniqueness` corrects the session
lifecycle and start-idempotency indexes without rewriting the foundation
migration.

The server owns viewer identity, timestamps, accepted time, content revision,
qualification, and completion. Existing bookmark rows remain the only bookmark
truth; historical bookmark churn is not claimed.

## Anonymous identity and topology

An absent/invalid credential is replaced at session start with 32 random bytes
protected by ASP.NET Data Protection. `nv_engagement` is HttpOnly, `Path=/`,
SameSite=Lax, fixed `Expires`/`Max-Age` 30 days, and Secure outside Development.
localhost ports are same-site but cross-origin: the client uses
`credentials: include` and the configured explicit CORS origin permits
credentials. Production must preserve a compatible scheme/registrable-site
topology or deliberately review `SameSite=None; Secure`.

Only a purpose-separated HMAC-SHA-256 digest is persisted. Raw token, raw IP,
and user-agent fingerprint are not stored. Verified JWT UserId always selects
authenticated identity; anonymous and authenticated histories never merge.

## Lifecycle, evidence, and aggregates

The frontend starts only after content success, uses a stable lifecycle key and
per-request UUIDs, sends every 30 seconds only while visible/non-idle, pauses
after 60 seconds, and ends best-effort. Three consecutive failures stop the
timer. Tracking never blocks Story/reader UI, bookmarks, or reading progress.

The server expires activity after two minutes and accepts the minimum of the
reported interval, 35 seconds, and server elapsed plus five seconds. Starts and
facts are idempotent; a reused key with changed payload is 409. The newer active
Episode session suppresses overlapping older-tab time.

- Story view: one per viewer/Story rolling 30 minutes.
- NOVEL: persisted block membership/final order are verified; qualification
  requires 30 seconds plus valid progress; completion requires final block,
  >=95 percent, and >=30 seconds.
- COMIC: persisted page membership/final order are verified; completion requires
  final page, >=95 percent, and >=20 seconds (qualification remains 30 seconds).
- VIDEO: the current youtube-nocookie iframe has no verified Player API channel.
  Sessions start, but visibility/client playback fields cannot qualify/complete.

First UTC viewer, accepted seconds, qualification, and completion update daily
rollups in the same save transaction. Engagement never touches
`Story.updated_at`. Hidden/unpublished/deleted content returns generic 404 at
start and activity; history remains and restore permits new sessions.

## Rate limits

Starts allow 30/minute per JWT subject, protected anonymous credential, or
fallback transient IP. Activity/end allow 12/minute per actor/session. 429 uses
Problem Details. IP is limiter-memory input only, never engagement persistence;
reader content endpoints are unaffected.

## Retention and privacy

`IEngagementMaintenanceService` provides bounded, idempotent operations (default
500, maximum 1000): facts expire after 30 days, sessions/daily identities after
90 days, and rollups after 25 months. Authenticated erasure removes linked
facts/sessions/daily identities while preserving permitted non-identifying
rollups. Anonymous linkage expires through cookie and retention. Moderation
audit is untouched.

No public maintenance endpoint or new scheduler exists. Deployment must invoke
cleanup from a trusted operational service scope. This is engineering support,
not a legal-compliance claim. Rollups older than raw retention cannot always be
fully rebuilt or corrected.

## Security and verification

Clients cannot submit UserId, digest, StoryType, server timestamps, cumulative
totals, qualified state, or completed state. Activity validates ownership,
lifecycle key, current public eligibility, sequence/idempotency, bounds,
server elapsed, and actual content identifiers. No raw fact feed, dynamic
analytics query, fingerprint, token logging, or public count exists.

Tests cover cookie attributes, raw-token absence, replay/conflict behavior,
NOVEL evidence, exact fact/aggregate increments, schema checks, and controller
visibility/idle/failure behavior. Migration proof uses the disposable
PostgreSQL/Testcontainers fixture applying migrations from zero.

Completion evidence added after review:

- burst tests accept normal starts/heartbeats, return 429 Problem Details after
  the configured limit, preserve reader access, and prove rejected activity
  creates no fact;
- concurrent PostgreSQL tests cover identical starts, view/daily uniqueness,
  stale-tab suppression, and serialization of competing daily aggregate writes;
- test-only PostgreSQL triggers force failures after tracked session/fact and
  aggregate changes. The transaction leaves no session, fact, daily viewer,
  qualification, completion, or aggregate fragment, and the same idempotency
  request succeeds after the trigger is removed;
- anonymous and JWT identities create independent daily viewers and cannot
  mutate each other's sessions;
- Episode hide rejects existing and new ingestion without changing facts or
  aggregates; restore permits a new session.

The separate clean-start proof used a disposable PostgreSQL 17 container. Every
migration was applied from zero, the Release executable returned health 200,
the normal vertical-slice smoke passed, and anonymous Story plus authenticated
Episode activity produced session, fact, daily-viewer, Story-daily, and
Episode-daily rows. The anonymous cookie was HttpOnly and only its digest was
persisted. The process and database container were disposed afterward; the
normal development database remains current. Migration rollback remains a
design review rather than an automated destructive operation.

The real browser workflow additionally verifies anonymous-to-authenticated
identity separation, cross-identity 404 ownership concealment, two-page
multi-tab suppression, moderator Episode hide/rejected ingestion, fact
preservation, restore/new start, and the full reader/Library/Progress regression
flow.

## Future path and limitations

Facts can later feed a transactional outbox/background rollup without changing
ingestion contracts. Epic 13 can use views/session starts, UTC uniques, accepted
time, qualified views, completions, and current bookmark truth.

Known non-goals: no public counts, Like, Creator Follow, Popular/Trending,
Recommendation, creator dashboard, advanced fraud detection, fingerprinting,
external pipeline, Redis, Kafka, or partitioning. VIDEO completion and cleanup
deployment scheduling remain limitations.
