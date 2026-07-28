# Social Graph Architecture

## Context

NovelVerse currently has user identity, creator profiles, bookmarks, moderation, and engagement sessions/daily rollups. Bookmarks are reader state, not historical social events. Epic 12C designs the smallest durable foundation for Story Likes and Creator Follows without changing runtime behavior.

## Decisions

### Like

Use a hybrid model: `story_likes` is the authoritative current-state row, keyed by `(UserId, StoryId)`, with `CreatedAt` and `UpdatedAt`. Like and unlike are idempotent state transitions protected by a unique constraint and a transaction. Do not create append-only like events in 12C; current state is sufficient for integrity and notification eligibility, while future event history can be introduced through an outbox without changing the row contract.

Anonymous readers cannot like. A hidden, unpublished, deleted, or inaccessible Story cannot be liked. Unlike removes the active row (or marks it inactive if retention policy later requires history); no historical churn is claimed by this design.

### Follow

Follow a creator profile, not an arbitrary user account. `creator_follows` uses `(FollowerUserId, CreatorProfileId)` as its natural key. CreatorProfile remains the stable public target even if the owning User changes display data. A user may follow only an active, public creator profile; self-follow is rejected. This leaves room for a future User-to-User social graph without conflating creator subscriptions with personal relationships.

### Counts and aggregates

Do not add `Story.like_count` or permanent counters to Story. The source rows are authoritative. A future derived aggregate (`story_social_daily` or equivalent) may be rebuilt from current rows and durable events; public counts are out of scope for 12C. Creator analytics and ranking consume derived, non-authoritative rollups with explicit freshness and moderation filters.

### Notifications

Like/Follow actions should emit an in-transaction domain fact or outbox-ready record, but 12C does not add a queue or notification delivery. The transactional outbox boundary is recommended for Epic 15 when reliable retries, fan-out, and retention are required. Until then, no notification is promised and no controller sends email/push synchronously.

## Moderation and privacy

Hidden Stories are excluded from public like/follow displays and ranking inputs. Existing like state is retained; hiding does not silently unlike users. A hidden Story must not generate a public notification. Restoring makes the current like state eligible again. Creator-profile hiding prevents new public follows and public follower exposure, but does not automatically hide authored Stories. Blocked users are excluded from follow/notification delivery and future social queries; existing rows are retained or anonymized according to privacy policy. Account deletion removes or unlinks user-owned social rows, while non-identifying rollups may remain. Anonymous users cannot create likes or follows.

## Integrity and concurrency

PostgreSQL unique constraints enforce one active Like and one Follow per natural key. Application idempotency handles retries; transactions and conflict handling protect concurrent toggles. A repeated like is a deterministic no-op response, as is repeated unlike. Changed idempotency payloads return 409. No client-supplied actor or count is trusted. Foreign keys are restrictive for historical records and indexes support target lookup, actor lookup, and active public queries.

## Recommendation readiness

Epic 14 needs durable facts for positive signals (active like, follow, bookmark), negative/eligibility signals (hide, archive, block), recency, creator/story relationships, and privacy-safe daily aggregates. It must not infer popularity from a permanent score. The proposed natural-key rows and future outbox event shape support candidates, graph traversal, moderation filtering, and rebuildable features without a schema rewrite.

## Alternatives evaluated

| Concern | Toggle row | Append-only events | Hybrid (selected) |
|---|---|---|---|
| Current integrity | Strong unique key | Requires projection | Strong current row |
| Rebuildability | Limited churn history | Excellent | Current truth plus optional events |
| Notifications | Requires change detection | Natural | Outbox-ready |
| Query cost | Lowest | Higher | Low for product reads |
| Privacy deletion | Direct row operation | Retention/unlink required | Both paths explicit |

Append-only-only was rejected for product reads because every toggle would require a projection. A row-only design was rejected as the sole long-term model because it cannot answer historical growth questions. A permanent counter column was rejected because it is difficult to reconcile after moderation, deletion, or retries.

## Phased path

12C: schema and service contracts, authorization, idempotent toggles, no public counts.

12D/15: transactional outbox and notification consumers.

14: recommendation candidates and derived social features.

Future scale may add asynchronous rollups or an external graph/search system only after measured need; no Redis, Kafka, or external analytics is required now.
