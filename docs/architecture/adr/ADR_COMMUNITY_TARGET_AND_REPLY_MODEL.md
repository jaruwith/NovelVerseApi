# ADR: Community Target and Reply Model

- Status: Accepted; policy-neutral retention blocker closed
- Baseline: `v1.2.0-alpha.1`
- Scope: Community v1

## Context

Community v1 needs discussion on both Story Detail and Episode Reader surfaces.
The model must preserve relational integrity, lifecycle concealment, bounded reads,
and a route-independent identity without accepting an unvalidated target ID.
Replies must be useful without creating recursive query, moderation, or deletion
semantics.

The alternatives considered were Story-only Comments, Episode-only Comments, a
weak polymorphic `(TargetType, TargetId)` pair, separate StoryComment and
EpisodeComment tables, and one strongly related discussion thread.

## Decision

Use one `CommunityThread` table and one `Comment` table.

`CommunityThread` contains `Id`, nullable `StoryId`, nullable `EpisodeId`, and
`CreatedAt`. `CHECK (num_nonnulls(story_id, episode_id) = 1)` requires exactly one target FK. Both FKs
are restrictive. Filtered unique indexes allow at most one thread per Story and
one per Episode. Threads are created lazily in the same transaction as the first
root Comment.

This is a polymorphic product concept implemented with concrete foreign keys. It
does not use a weak target enum plus an unconstrained identifier. An Episode
thread references its Episode; Story lifecycle eligibility is resolved through
the Episode's owning Story.

`Comment` contains both `ThreadId` and nullable `ParentCommentId`:

- `ParentCommentId = null` means a root Comment.
- A non-null parent means a Reply.
- Replies may target roots only; maximum depth is one.
- `(Id, ThreadId)` is unique and a composite self-FK from
  `(ParentCommentId, ThreadId)` to `(Id, ThreadId)` prevents cross-thread replies.
- A check constraint prevents direct self-parenting.
- The create-Reply transaction also verifies that the parent has no parent and
  remains eligible, preventing depth-two replies and cycles.
- A PostgreSQL `BEFORE ROW` trigger rejects a non-null parent whose own
  `ParentCommentId` is non-null and rejects later parent/thread changes. The
  composite FK alone cannot enforce this cross-row root-only rule.

Root Comments and Replies use separate keyset-paginated projections. No endpoint
recursively loads a tree. Roots default to oldest-first; Replies are oldest-first.

## Lifecycle rules

- A moderator-hidden root conceals the entire reply subtree publicly.
- An author- or account-deleted root is projected as a neutral tombstone only
  while projectable Replies remain; otherwise it is omitted.
- Deleted or hidden Replies are omitted.
- No Reply may be created beneath a hidden or deleted root.
- Target unavailability conceals the complete thread before Comment state is
  considered.
- Restrictive Thread FKs prohibit physical Story/Episode deletion in v1; current
  soft deletion retains the thread, and no cascade is permitted.

These rules preserve conversation context without disclosing moderation reasons,
deleted authors, or removed bodies.

## Consequences

Benefits:

- Story and Episode routes share one contract and implementation.
- Real FKs protect every target and Reply relationship.
- Moderation, privacy cleanup, pagination, and future target additions have one
  bounded model.
- One-level Replies avoid recursive SQL, unbounded payloads, and ambiguous
  ancestor lifecycle rules.

Costs:

- Exactly-one-target and partial uniqueness constraints must be tested on the
  supported PostgreSQL version.
- EF configuration needs a composite alternate key for the self-FK.
- The root-only defense requires an explicitly reviewed PostgreSQL row trigger in
  the additive migration as well as the application/domain check.
- A future target type requires an explicit nullable FK, check-constraint update,
  migration, route, and eligibility policy; it cannot be added silently.

## Rejected alternatives

- **Story only / Episode only:** fails the approved cross-surface journey.
- **`TargetType` plus `TargetId`:** cannot provide strong target referential
  integrity.
- **Separate Comment tables:** duplicates moderation, privacy, Like, and API
  behavior.
- **Flat-only Comments:** does not satisfy the approved Reply journey.
- **Unlimited or multi-level threading:** creates unbounded read and lifecycle
  complexity without v1 evidence.

## Validation obligations

PostgreSQL integration tests must prove the exactly-one-target constraint and
trigger,
per-target uniqueness, same-thread composite FK, root-only parent rule, cycle and
cross-target rejection, concurrent first-thread creation, target eligibility,
root/Reply ordering, keyset stability, and hidden/deleted-parent behavior.
