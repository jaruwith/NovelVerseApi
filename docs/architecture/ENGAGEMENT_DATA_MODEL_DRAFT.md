# Engagement Data Model Draft

This is a review contract for Epic 12B, not a migration. Names may be adjusted
to match final EF configuration, but the responsibilities and constraints are
decided here.

## Ownership map

```text
Story ──< Episode
  │          │
  └──< engagement_sessions >── User? / anonymous digest
               │
               └──< engagement_activity_facts

engagement_daily_viewers ── unique fact by UTC date/viewer/target/metric
story_engagement_daily   ── derived daily Story aggregate
episode_engagement_daily ── derived daily Episode aggregate

story_bookmarks          ── existing independent bookmark source of truth
reading_progress         ── existing authenticated resume source of truth
```

## `engagement_sessions`

Purpose: durable, server-owned summary of a Story-detail or Episode consumption
session.

Proposed columns:

- `id uuid` primary key, server generated;
- `idempotency_key uuid` required and globally unique;
- `session_kind` enum/string: `STORY_DETAIL` or `EPISODE`;
- `story_id uuid` restrictive FK, required;
- `episode_id uuid` restrictive FK, nullable only for Story-detail sessions;
- `story_type` snapshot for interpretation, derived by server;
- `user_id uuid` restrictive nullable FK;
- `anonymous_viewer_digest bytea` nullable;
- exactly one viewer column must be non-null;
- `viewer_day date` UTC date derived by server;
- `content_revision` integer/string derived from current content shape;
- `started_at`, `last_accepted_at`, `ended_at`, `expires_at` as `timestamptz`;
- `accepted_active_seconds integer` non-negative;
- `highest_progress_basis_points smallint` constrained to 0..10000;
- `qualified_at`, `completed_at` nullable `timestamptz`;
- `state`: `ACTIVE`, `ENDED`, `EXPIRED`, `CONTENT_UNAVAILABLE`;
- optional optimistic `version integer`.

Constraints:

- Episode kind requires `episode_id`; Story-detail kind forbids it.
- Viewer identity is mutually exclusive.
- Server totals cannot be negative and progress cannot exceed 10000.
- `completed_at` requires qualification and type-specific evidence.
- idempotency key reuse with a different canonical request hash conflicts.

Indexes:

- unique B-tree on `idempotency_key`;
- `(story_id, started_at desc, id)` for retained Story analysis;
- partial `(episode_id, started_at desc, id)` where Episode is not null;
- partial `(user_id, started_at desc)` where User is not null, supporting export
  and erasure;
- partial `(anonymous_viewer_digest, started_at desc)` for bounded anonymous
  lookup and expiry;
- `(state, expires_at)` for bounded expiration work.

An active-session lease is enforced by an application transaction that locks
the viewer's recent target sessions and ends/supersedes an existing lease.
PostgreSQL cannot express a two-minute moving-time partial unique predicate
safely. Daily uniqueness still prevents multi-tab count inflation.

Retention: 90 days. Personally linked columns are erasable/unlinkable sooner on
an approved request. Restrictive FKs prevent accidental content/user cascade;
privacy deletion uses an explicit workflow.

Source status: source-of-truth session fact and trusted summary.

## `engagement_activity_facts`

Purpose: append-only accepted Episode activity increments and progress evidence.
This is not a general analytics payload.

Proposed columns:

- `id uuid` primary key and required request idempotency key;
- `session_id uuid` restrictive FK;
- `sequence integer` positive;
- `received_at timestamptz` server time;
- `accepted_active_seconds smallint` constrained to 0..35;
- `progress_basis_points smallint` nullable, constrained to 0..10000;
- `evidence_kind`: `NOVEL_SCROLL`, `COMIC_PAGE`, `VIDEO_PLAYBACK`,
  `VISIBILITY_FLUSH`, or `END`;
- `evidence_position integer` nullable and type-checked by application;
- `content_revision` copied from the validated session;
- `request_hash bytea` for safe same-key replay detection.

Constraints and indexes:

- primary key makes retry acceptance exactly once;
- unique `(session_id, sequence)` prevents reordered duplicate sequence use;
- B-tree `(session_id, received_at, id)`;
- B-tree on `received_at` initially for retention deletion;
- consider a BRIN on `received_at` only after millions of ordered rows and an
  `EXPLAIN (ANALYZE, BUFFERS)` comparison justify it.

Retention: 30 days. Rows are immutable to product APIs. Source status:
source-of-truth accepted activity fact during retention.

JSONB is rejected for core evidence. Typed columns and enums provide bounded
payloads, query plans, validation, and migration visibility. A small versioned
JSON extension could be reconsidered only for provider-specific evidence that
cannot be represented safely, and must never contain URLs, tokens, raw user
agents, IPs, or free text.

## `engagement_daily_viewers`

Purpose: the exact daily uniqueness fact used to decide whether a unique metric
increments.

Proposed key dimensions:

- `metric_date date`;
- `metric_kind`: `STORY_DETAIL_VIEW`, `EPISODE_VIEW`,
  `QUALIFIED_EPISODE_VIEW`, or `EPISODE_COMPLETION`;
- `story_id uuid` restrictive FK;
- `episode_id uuid` nullable restrictive FK;
- `user_id uuid` nullable restrictive FK;
- `anonymous_viewer_digest bytea` nullable;
- `first_session_id uuid` restrictive FK;
- `created_at timestamptz`.

Use two partial unique indexes because PostgreSQL null semantics otherwise allow
duplicates:

- `(metric_date, metric_kind, story_id, episode_id, user_id)` where User is not
  null;
- `(metric_date, metric_kind, story_id, episode_id,
  anonymous_viewer_digest)` where anonymous digest is not null.

The application derives the metric date from server time. Retention is 90 days,
enabling exact day/week/month creator analytics within that window. Privacy
erasure deletes linked viewer facts and rebuilds affected daily unique counts.
Source status: bounded uniqueness fact.

## Daily aggregates

### `story_engagement_daily`

Primary key `(metric_date, story_id)`. Proposed counters:

- `story_detail_views`;
- `unique_story_viewers`;
- `episode_views`;
- `qualified_episode_views`;
- `unique_episode_viewers` (Story-level daily union, not sum of Episodes);
- `accepted_active_seconds`;
- `completions`;
- `updated_at`.

### `episode_engagement_daily`

Primary key `(metric_date, episode_id)`, restrictive Story and Episode FKs.
Proposed counters:

- `episode_views`;
- `unique_viewers`;
- `qualified_views`;
- `unique_qualified_viewers`;
- `accepted_active_seconds`;
- `completions`;
- `updated_at`.

All counters are non-negative `bigint`. Aggregate rows are updated through
atomic `INSERT ... ON CONFLICT ... DO UPDATE` expressions in the same
transaction as the accepted fact. They must never accept client totals.

Daily aggregates contain no viewer identity. Default retention is 25 months,
enough for year-over-year product questions while a formal retention policy is
developed. Moderation and deletion do not rewrite historical rows; query
authorization and current visibility decide whether they are returned.

## Existing reader state

`story_bookmarks` is already unique on `(user_id, story_id)`, with restrictive
FKs and useful Story/User indexes. It remains the authoritative current bookmark
state. Bookmark creation/removal must not be mirrored into engagement events.
Future daily bookmark snapshots may record aggregate deltas with provenance,
but current count is always derivable from bookmark truth.

`reading_progress` remains one authenticated row per User/Story and records the
latest Episode for resume behavior. It is not an anonymous event, active-time
fact, view, or completion record. Engagement writes and progress writes may
occur near each other but have independent failure behavior.

## Deletion and rebuild

- Story/Episode soft deletion blocks new sessions; restrictive FKs retain facts.
- Account erasure explicitly deletes/unlinks User-linked sessions and daily
  viewer facts before account deletion, then rebuilds affected rollups inside
  the retained window.
- Anonymous facts expire by retention and are not re-identifiable without the
  short-lived cookie subject and server secret.
- Aggregate rebuild reads retained sessions, activity, and daily-viewer facts
  into a shadow table or transactionally replaces a bounded date range.
- Legal hold is an explicit policy flag/workflow, not a hidden exception in
  ordinary retention code.

## Scale assumptions

Assume 1.5 Episode sessions per daily reader, 12 active minutes per session, and
a 30-second heartbeat:

| Daily readers | Sessions/day | Activity facts/day | Approx. fact+index bytes/day at 350 B | 30-day activity footprint |
|---:|---:|---:|---:|---:|
| 1,000 | 1,500 | 36,000 | 12.6 MB | 378 MB |
| 100,000 | 150,000 | 3,600,000 | 1.26 GB | 37.8 GB |

These are planning estimates, not measurements of production behavior. Actual
row width, index amplification, session length, and autovacuum must be measured
in Epic 12B. At current local scale, ordinary unpartitioned tables are simpler.
Monthly range partitioning becomes a design review when facts sustain one
million/day, the table reaches 50 GB, or retention deletion/autovacuum misses
its operational objective.

For context, the 2026-07-28 local database was about 10 MB. Existing relation
sizes including indexes were 304 kB for Episodes, 192 kB for Stories, 88 kB for
reading progress, and 72 kB for bookmarks. A read-only grouped bookmark-count
plan over 25 fixture rows completed in 0.092 ms. Those measurements justify
retaining bookmarks as normalized truth and rejecting speculative cache,
partition, extension, or external-pipeline work.
