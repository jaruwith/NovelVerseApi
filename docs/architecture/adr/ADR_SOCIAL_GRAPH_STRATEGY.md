# ADR: Social Graph Strategy

- Status: Accepted for Epic 12C design
- Date: 2026-07-28

## Decision

Use relational current-state aggregates for social actions: one unique `story_likes` row per user/story and one unique `creator_follows` row per user/creator profile. Keep engagement facts and bookmark rows as separate sources of truth. Add an outbox-ready domain boundary, but defer a transactional outbox implementation and notification delivery until Epic 15.

## Why

The current PostgreSQL-backed Clean Architecture already provides server-side identity, moderation visibility, restrictive lifecycle rules, and transactional tests. Natural-key rows give deterministic toggle behavior, simple IDOR protection, and efficient reads at current scale. Derived analytics can be rebuilt or introduced later without making Story or User rows carry mutable counters.

## Alternatives

1. **Toggle rows only** — simplest and strongly consistent, but cannot reconstruct like/follow churn or reliable notification history.
2. **Append-only social events only** — best history and event semantics, but product reads require projections and more operational work immediately.
3. **Permanent counters on Story/Profile** — fast reads, but retries, moderation, deletion, and reconciliation create correctness risk.
4. **External graph/event platform** — future scale option, rejected now because it adds infrastructure and weakens local/Testcontainers simplicity.
5. **Hybrid current rows plus optional event/outbox records (selected)** — preserves simple authoritative reads while keeping a clean migration path for notifications and analytics.

## Consequences

Positive: unique constraints prevent duplicates; retries are safe; hidden content can be filtered centrally; creator targeting is stable through CreatorProfile; recommendation inputs remain explicit.

Trade-off: 12C cannot report historical toggle churn or send notifications. Those capabilities require the later outbox/event retention decision. Public counts remain deliberately absent to avoid misleading precision and cache/moderation leaks.

## Invariants

- Actor is the verified JWT UserId; anonymous actors cannot mutate the graph.
- Like target must be an eligible public Story; Follow target must be an eligible public CreatorProfile.
- Repeated same-state requests are idempotent; opposite-state requests are transactional.
- `(UserId, StoryId)` and `(FollowerUserId, CreatorProfileId)` are unique.
- Hiding does not erase state or emit public notifications.
- Account deletion and privacy operations remove/unlink user-identifying rows without rewriting permitted non-identifying aggregates.
