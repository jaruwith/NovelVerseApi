# ADR: Engagement Facts and Aggregation Strategy

- Status: Proposed for Epic 12B
- Date: 2026-07-28
- Decision owners: Platform architecture, backend, frontend, privacy review
- Scope: Engagement measurement only; no production implementation in Epic 12A

## Context

NovelVerse currently has reliable normalized source data for bookmarks and
authenticated reading progress, but it has no view, active-time, completion, or
unique-viewer facts. Public discovery is a direct relational projection.
Moderation visibility is independent of publication state and is enforced by
public queries. The current PostgreSQL development database is about 10 MB and,
after deterministic smoke/E2E fixtures, contains roughly 147 Stories, 138
Episodes, 80 Users, 63 progress rows, and 21 bookmarks.

Future Popular, Trending, recommendations, and creator analytics require
rebuildable and precisely defined inputs. A route request or client-maintained
counter is not trustworthy enough. Conversely, an external event platform,
queue, or permanently retained clickstream is not justified at current scale.

## Decision drivers

- Facts and derived aggregates must be distinguishable.
- Network retries, refreshes, React retries, and concurrent tabs must not inflate
  counts.
- Both authenticated and anonymous readers must work with minimal personal data.
- The server owns identity resolution, timestamps, accepted active time,
  qualification, and completion decisions.
- Historical facts must be rebuildable within a defined retention window.
- Public and author analytics must never bypass publication, ownership, or
  moderation rules.
- PostgreSQL/Testcontainers must be able to exercise the complete design.
- The implementation must have a clean path to asynchronous aggregation without
  requiring that complexity in Epic 12B.

## Options

| Option | Correctness and idempotency | Rebuildability | Write/read cost | Privacy and retention | Operations | Fit for Epic 12B |
|---|---|---|---|---|---|---|
| A. Direct counters only | Weak. Lost updates can be handled, but refresh and retry semantics become embedded in counter code. | None after a bad increment. | Lowest writes and fast reads. | Small footprint, but no evidence for correction or erasure impact. | Simple initially; difficult to audit. | Rejected. It cannot produce trustworthy unique, qualified, completion, or time metrics. |
| B. Append-only raw events only | Strong with event IDs and unique constraints. | Excellent while events remain. | Highest write volume; every query requires aggregation or materialized views. | Encourages excessive retention and event payload growth. | Vacuum, retention, and query management become central immediately. | Rejected as the primary model. Raw-only moves all complexity to reads and retention. |
| C. Session facts plus transactional aggregates | Strong with server sessions, idempotent activity facts, uniqueness windows, and one transaction. | Facts rebuild retained aggregates; aggregates serve reads. | Moderate writes and cheap reads. | Explicit short fact retention and longer non-identifying rollups. | Uses existing PostgreSQL and transaction patterns. | **Selected.** It is the smallest coherent trustworthy foundation. |
| D. Session facts plus asynchronous aggregation/outbox | Strong if consumers are idempotent. | Excellent. | Fast ingestion, eventual aggregates, additional outbox and worker writes. | Similar to C, with another retained delivery log. | Requires worker monitoring, replay, lag, and deployment. | Deferred migration path once synchronous write cost or analytics lag is measured. |
| E. External analytics/event platform | Depends on vendor and delivery semantics. | Potentially high, vendor-dependent. | Scales well but adds network delivery and duplicated storage. | Data processing, residency, deletion, and vendor contracts become material. | Highest local and production complexity. | Rejected. No current scale or operational need demonstrates value. |

Materialized views and direct SQL aggregation were also considered for reads.
They do not solve ingestion idempotency or identity windows. Materialized views
also require refresh orchestration. They may be useful for a later internal
analysis workload, not as the Epic 12B source of truth.

## Selected architecture

Epic 12B should implement a PostgreSQL hybrid within Option C:

1. `engagement_sessions` stores one server-validated Story-detail or Episode
   consumption session and its trusted summary.
2. `engagement_activity_facts` stores append-only, idempotent, server-accepted
   activity increments for Episode sessions. Payloads are typed and minimal.
3. `engagement_daily_viewers` stores the daily uniqueness fact needed to make a
   view increment exactly once per viewer, target, metric, and UTC date.
4. `story_engagement_daily` and `episode_engagement_daily` are derived daily
   aggregates updated in the same transaction as an accepted fact.
5. `story_bookmarks` remains the sole bookmark truth. Engagement ingestion must
   not emit duplicate bookmark events. Bookmark counts are queried from that
   table or snapshotted into a future rollup with explicit provenance.

Session and activity rows are facts. Daily stats are derived and rebuildable
for the fact-retention window. A daily rollup older than the retained facts is
the retained non-identifying historical statistic, not an invented raw fact.
No permanent `view_count`, `popularity_score`, or `trending_score` column is
added to Story or Episode.

### Transaction boundary

Session start or activity acceptance, the daily-viewer insert, applicable daily
aggregate changes, and session-summary changes commit in one PostgreSQL
transaction. A unique violation is translated into deterministic replay or
duplicate behavior. There must be no successful aggregate update without its
fact and no committed fact without the matching aggregate update.

### Consistency

- Ingestion responses and internal daily aggregates are exact after commit.
- Public counts are not exposed in Epic 12B.
- Future creator analytics may read committed daily aggregates and tolerate
  seconds of cache staleness, but not cross-tenant leakage.
- Future Popular/Trending generation may be eventually consistent.
- Moderation concealment is immediate because analytics and ranking queries
  must join current visibility eligibility rather than copy it into facts.

## Required metric decisions

1. **Story view:** a visible, successful public Story-detail render followed by
   an accepted Story-detail session start. Discovery API inclusion and card
   rendering are not Story views. The same viewer/Story is counted at most once
   per 30-minute deduplication window, while daily unique is once per UTC date.
2. **Episode view:** a public reader successfully renders the Episode content
   representation while the document is visible, followed by an accepted
   Episode session start. It is counted once per viewer/Episode per 30-minute
   deduplication window.
3. **Qualified Episode view:** distinct from route load. It requires at least
   30 accepted active seconds and valid type-specific progress evidence. Video
   without provider playback evidence cannot qualify.
4. **Unique-viewer window:** UTC calendar day. Authenticated and anonymous
   viewers are independently unique. Cross-device anonymous deduplication is
   intentionally unsupported.
5. **Authenticated identity:** verified JWT `UserId`; the client cannot submit
   a user ID.
6. **Anonymous identity:** a first-party random subject in an encrypted,
   authenticated, HttpOnly cookie. The database stores only a keyed digest.
7. **Anonymous expiration:** 30 days absolute. A new subject is issued after
   expiry or cryptographic-key retirement. It is not a durable fingerprint.
8. **Login merge:** anonymous facts are not merged into a User account. Existing
   anonymous facts remain anonymous; new sessions use JWT identity.
9. **Inactivity timeout:** two minutes since the last accepted active signal.
10. **Heartbeat:** activity every 30 seconds while visible and non-idle, plus
    best-effort visibility/navigation flush and optional end request.
11. **Maximum increment:** 35 seconds per activity request and never more than
    server-observed time since the prior accepted activity plus five seconds.
12. **NOVEL completion:** highest validated scroll/content progress at least
    95%, final published block reached, and at least 30 accepted active seconds.
13. **COMIC completion:** final current published page visibly reached, at least
    95% page coverage for the session's page-count revision, and at least 20
    accepted active seconds.
14. **VIDEO completion:** provider playback position at least 90% or a verified
    ended event, known duration, and at least 30 accepted playback seconds.
    Without supported provider events/duration, completion remains unknown.
15. **Source of truth:** retained sessions, activity facts, daily-viewer facts,
    and existing bookmarks; not client counters.
16. **Derived strategy:** synchronous daily rollups in the fact transaction.
17. **Idempotency:** required UUID `Idempotency-Key` for session starts, activity,
    and end calls; globally unique fact/event IDs at the database boundary.
18. **Replay:** identical replay returns the prior safe result; same key with a
    different payload returns 409 Problem Details.
19. **Retention:** activity facts 30 days; sessions and daily viewer facts 90
    days; daily non-identifying rollups 25 months by default, subject to policy.
20. **Privacy deletion:** delete or unlink personally linked facts and rebuild
    affected retained rollups; retain only non-identifying aggregate statistics
    unless legal hold applies.
21. **Moderation:** facts remain historical; hidden content stops accepting
    activity, disappears from public metrics/ranking, and emits no moderation
    identity or reason.
22. **Content deletion:** new ingestion is rejected; retained facts follow
    retention/privacy policy; public and ranking queries exclude the target.
23. **Likes:** not in Epic 12B.
24. **Creator follows:** not in Epic 12B.
25. **Public counts:** not displayed or exposed in Epic 12B.
26. **Minimum API:** start session, submit activity, and best-effort end session.
27. **Rate limiting:** per viewer/session plus coarse transient per-IP limits.
28. **Indexes:** ordinary B-tree and partial indexes first; BRIN only after
    activity volume is measured; no extension.
29. **Partitioning threshold:** consider monthly range partitions after a
    sustained one million activity facts/day, 50 GB table size, or unacceptable
    retention/vacuum time, whichever occurs first.
30. **Outbox migration:** preserve fact IDs and daily aggregate keys; later add
    an outbox write to the same transaction and make async consumers idempotent.
31. **Epic 13 signals:** qualified views, daily unique viewers, accepted active
    time, completion, session starts, and bookmark truth/snapshots.
32. **Known limitations:** anonymous cross-device duplication, blocked/lost
    browser signals, unsupported video-provider events, bots with many
    identities, and exact unique counts outside retained viewer facts.

## Why Like and Follow are separate

Like is a user-visible reversible social action with its own authorization,
uniqueness, notifications, and UI semantics. Follow is a creator social graph
with privacy, feed, notification, and block implications. Neither is necessary
to define trustworthy consumption metrics. Both should be proposed as Epic 12C
Social Engagement after the measurement foundation, not smuggled into 12B.

## Migration path

When PostgreSQL write amplification, rollup latency, or operational evidence
justifies it:

1. add a transactional outbox beside accepted facts;
2. publish immutable fact IDs after commit;
3. run idempotent aggregate consumers that upsert the same daily keys;
4. compare async and synchronous aggregates during a shadow period;
5. switch aggregate ownership only after reconciliation;
6. introduce range partitioning for activity facts;
7. consider an external analytics sink only for internal analysis, while the
   product database retains authoritative product-facing aggregates.

No external system may become an authorization or public-visibility authority.

## Consequences

The design writes more than a direct counter but provides deterministic retries,
daily uniqueness, bounded history, and repairability. Transactional aggregates
are simple at current scale but add write amplification; instrumentation must
measure transaction duration and contention. The absence of public counts keeps
the first implementation focused on trustworthy data rather than potentially
misleading presentation.
