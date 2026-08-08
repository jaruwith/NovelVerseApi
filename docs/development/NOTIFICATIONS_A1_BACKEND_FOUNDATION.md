# Notifications A1 Backend Foundation

Date: 2026-08-04
Baseline: `345da73d1cf0475242ec1457c2a45af3bcbb8a93` on
`feature/notifications-architecture`

## Scope and status

A1 implements the PostgreSQL transactional-outbox contract, API-hosted leased
worker, idempotent inbox materialization, privacy unlink integration, and the
four authenticated read-state APIs. It does not connect Community, Follow, or
Moderation producers and adds no frontend, realtime transport, external broker,
preference, grouping, retention, or replay endpoint.

Functional and reliability tests pass. The original target-scale mark-all run
failed at 3,788.784 ms for 100,000 rows. Performance closure traced the cost to
the partial unread index and lack of reusable heap space, added one measured
storage migration, and produced a durable 30-sample p95 of 373.329 ms against
the 500 ms target. The Mark All blocker is closed without changing API/cutoff,
one-command, exact-count, or durability semantics.

The original sustained-worker run found 136.297 simple materializations/s
against the architecture's >=500/s target. Worker closure retained that failure
history, corrected the fixture's mixed numerator and missing warm-up, reduced
the worker's SQL/connection churn, and passed five independent target-scale
runs at 517.321--543.397 valid new materializations/s. The sustained worker and
Mark All A1 performance blockers are closed. This document records A1 truth; it
is not final Notifications evidence or a production SLO.

## Schema and event envelope

Migration `20260804045625_NotificationsA1BackendFoundation` creates
`notification_outbox_events` and `notifications`. Performance migration
`20260804090851_NotificationsA1MarkAllPerformance` drops only the measured-harmful
partial unread index and sets Notifications table `fillfactor = 50`; total
migration count is 18.

The private outbox envelope contains UUID event identity, allow-listed event type,
schema version 1, UTC occurrence/availability times, nullable actor, required
recipient, allow-listed target and aggregate identities, positive aggregate
version, an exact 32-byte semantic deduplication key, JSONB payload capped at
4,096 bytes, attempts, lease ownership/expiry, terminal timestamps/outcome, and
an allow-listed redacted error code/time. Database checks enforce type/version,
hash/payload size, timestamp ordering, attempts 0..8, lease pairing, mutually
consistent pending/processed/dead-letter states, terminal unleased state, and
plain-text snapshot safety. Recipient and actor FKs are restrictive.

The inbox row contains recipient, type, nullable actor and safe actor label,
target identity, safe title/route snapshot, optional moderation outcome, source
occurrence as `CreatedAt`, nullable server-owned `ReadAt`, source event UUID, and
semantic deduplication key. It contains no HTML, Markdown, body/evidence/note,
arbitrary URL, unread counter, grouping, dismissal, or mutable user content.

Unique keys enforce outbox semantic identity, inbox source-event identity, and
recipient/semantic identity. Retained query indexes are:

- inbox all-feed `(recipient_user_id, created_at DESC, id DESC)`;
- inbox actor privacy index;
- outbox pending/available, lease-expiry, dead-letter, aggregate-order,
  recipient and actor indexes;
- required semantic/source uniqueness indexes.

There is deliberately no index whose predicate or key contains `ReadAt`.
Unread feed/count remain recipient-bounded through the all-feed and recipient-
leading uniqueness indexes. Reserving half of each new heap page allows the
same-size read-state version to be HOT-updated instead of rewriting every index.

## Writer, materializer, and worker

`INotificationOutboxWriter` accepts typed server-derived intents, strictly
serializes allow-listed versioned payloads, canonicalizes the semantic identity,
computes SHA-256, and attaches the row to the caller's `NovelVerseDbContext`.
It never calls `SaveChanges`, so source and intent share the caller transaction.
Tests prove commit, rollback, cancellation, equivalent replay, and distinct
semantic intent behavior without a production producer.

The materializer dispatches only the six approved event names at schema version
1. A1 fixtures cover actor-present, actor-null/system, routable target, and safe
unavailable target projections. It rechecks an ACTIVE, nondeleted recipient,
suppresses interpersonal self-notifications, validates typed payloads/routes, and
atomically inserts the inbox row and finalizes the outbox row. Source-event and
semantic uniqueness make replay idempotent. Invalid payload/schema/type is a
permanent nonprocessable event and cannot poison unrelated progress.

The hosted worker uses a two-phase lease model. One PostgreSQL CTE claims at most
100 eligible rows with `FOR UPDATE SKIP LOCKED`, a random per-process owner, and a
30-second lease. Four consumers use guarded attempt starts, ten-second renewal,
deterministic advisory locks for actor/recipient ordering, short materialization
transactions, and ownership-checked finalization. Polling defaults to two seconds
with bounded jitter. Cancellation stops claim/processing, renewal is cancelled
after each batch, and database-cycle failures back off without exposing payloads.
Delivery is at-least-once, never claimed as exactly-once.

Throughput closure keeps the guarded start as its own durable transaction. Claim
returns only the internal actor/recipient affinity needed to place same-recipient
rows on one of four bounded lanes. Each lane reuses one scoped DbContext and
pooled connection for its share of the batch. Per event, a single Npgsql batch
sends `BEGIN`, ascending actor/recipient advisory locks, one atomic CTE, and
`COMMIT` in one network round trip. The CTE reloads and ownership-checks the
envelope, rechecks current recipient eligibility, performs the exact duplicate/
integrity decision, inserts with database uniqueness, and finalizes the outbox.
Inbox insert and `ProcessedAt` remain one materialization transaction; stale
owners cannot finalize and one poison event cannot roll back another event.

Attempts are counted when guarded processing starts. Transient defaults after
failed attempts 1..7 are 5 seconds, 30 seconds, 2 minutes, 10 minutes, 1 hour,
1 hour, and 1 hour. Attempt 8 dead-letters. Invalid contract/schema/payload and
integrity conflicts dead-letter immediately with allow-listed classifications;
no exception text or payload is persisted/logged. An expired eighth lease moves
directly to `LEASE_EXPIRED` dead-letter without a ninth start. There is no public
or automatic replay endpoint.

## Privacy unlink

The existing internal privacy boundary now takes the Notifications advisory lock
and marks the account Deleted before cleanup. Actor unlink nulls inbox/outbox actor
IDs and labels and removes creator/user-profile route authority while preserving a
generic understandable row. Recipient unlink set-deletes its inbox and all
pending/retry/processed/dead-letter outbox rows. It is transactional, idempotent,
set-based, and uses deterministic lock ordering.

PostgreSQL tests queue privacy and worker operations behind an explicit advisory
lock and observe both waiters in `pg_stat_activity`. Both FIFO orderings pass:
unlink-first prevents materialization, while worker-first materializes and the
following unlink removes the row. Actor unlink before and after materialization,
pending actor scrubbing, processed recipient cleanup, unrelated-user preservation,
and repeated unlink are covered. Production account deletion must continue to
invoke this internal privacy orchestrator before physical User removal.

## Cursor and read APIs

The cursor is canonical Base64URL over a versioned payload binding a keyed hash of
the recipient, All/Unread filter, page size, ordering timestamp, Notification UUID,
and HMAC key ID. HMAC-SHA256 uses deployment-shared current/previous keys,
constant-time verification, startup validation, and no independent expiry. Raw
User IDs and secrets are absent. Malformed, noncanonical, tampered, cross-recipient,
wrong-filter, and wrong-size cursors produce 400.

Routes are:

- `GET /api/v1/notifications` — default 20/max 50, newest-first keyset feed;
- `GET /api/v1/notifications/unread-count` — exact derived `long` count;
- `PUT /api/v1/notifications/{notificationId}/read` — recipient-scoped,
  concealed missing/foreign row, idempotent 204;
- `PUT /api/v1/notifications/read-all` — idempotent 204 with a UTC cutoff captured
  by the controller before recipient/rate work. Only rows with
  `CreatedAt <= requestCutoffUtc` change; later rows remain unread.

Every operation derives authority only from JWT, requires an ACTIVE account, uses
one SQL command after serialization, propagates cancellation under the two-second
request budget, and returns `private, no-store`. The feed projects bounded columns
without graph loading or N+1 work and caps serialized responses below 128 KiB.

Rate-limit defaults are independent fixed windows per JWT recipient with zero
queue: feed 60/minute, unread count 120/minute, mark-one 60/minute, and mark-all
10/minute. Partition storage is capped at 4,096 with 120-second idle eviction.
Rejection is a 429 Problem Details response with `Retry-After` and no service SQL.
The worker bypasses public limiters. Limits remain per API process; an equivalent
distributed strategy is a horizontal-scale launch gate.

Runtime OpenAPI proves bearer security and the four paths with DTO/Problem Details
responses. No recipient parameter, event-creation, outbox, debug, worker,
dead-letter, or replay route is exposed.

## Observability and security

Low-cardinality `System.Diagnostics.Metrics` instruments processing outcomes,
materialization, retry/dead-letter, duplicate/suppression, backlog observation,
batch size/duration, feed/unread latency, response bytes, read outcomes,
rate-limit outcome, cursor failure class, timeout, and privacy cleanup. Logs use
allow-listed classification only and exclude User IDs, labels, payloads, routes,
text, cursors, secrets, JWTs, moderator data, and raw database exceptions.

Review found no open Critical, High, Medium, or Low security finding in
identity authority, IDOR concealment, route construction, payload deserialization,
dedupe/replay, claim ownership, crash gap, poison isolation, unlink races, query
bounds, cache policy, or secret handling. Informational launch gates are retained
below. The sustained-worker throughput failure is an implementation blocker, not
a security finding.

## Verification

- Release build: succeeded, zero warnings/errors.
- Focused Notifications suite: 15/15 passed against PostgreSQL 16.
- Full backend suite: 240/240 passed twice consecutively (2m32s, 2m45s),
  skipped 0.
- Clean database: empty PostgreSQL 16, 18 migrations from zero, no pending
  migrations, safe downgrade/reapply, actual Release API, five health checks,
  runtime OpenAPI, existing vertical-slice smoke, and deterministic cleanup pass.
- Model drift: none.
- NuGet direct/transitive vulnerability scan: no known vulnerabilities from the
  configured sources.
- SQL budgets: feed/count/mark-one/mark-all each one command; rate rejection adds
  no command; maximum observed feed response remains below 128 KiB.

The opt-in fixture is `scripts/measure-notifications-a1-target-scale.ps1 -Run`.
It creates and always removes an exact uniquely named PostgreSQL 16 container,
applies all migrations, loads 1,000,000 inbox rows (100,000 for one recipient),
1,000,000 processed outbox rows, and 100,000 mixed pending/retry/dead rows. The
final closure runs measured:

| Operation | Samples | p50 ms | p95 ms | Gate | Result |
|---|---:|---:|---:|---:|---|
| warm 50-row feed | 100 | 0.025 | 0.034 | p95 <= 100 | pass |
| exact unread count | 100 | 12.161 | 13.006 | p95 <= 75 | pass |
| mark one | 100 | 0.189 | 0.298 | p95 <= 75 | pass |
| dead-letter lookup 50 | 100 | 0.036 | 0.055 | p95 <= 100 | pass |
| worker claim 100 | 30 | 5.452 | 7.102 | p95 <= 100 | pass |
| mark all, 100,000 rows | 30 | 354.806 | 379.496 | p95 < 500 | pass |
| recipient cleanup, 100,000 inbox + 10,000 outbox + actor scrub | 30 | 160.537 | 187.358 | p95 <= 2,000 | pass |
| original mixed/cold worker run | 5,000 events | 140.706 events/s interval p50 | 136.297 events/s sustained average | >=500/s | fail (retained history) |
| final valid-new worker run | 5 x 5,000 events | 519.359 events/s run p50 | 525.242 events/s mean | >=500/s each run | pass |
| final 100-event batch cohort | 250 cohorts | 159.106 median run p50 | 176.961 maximum run p95 | p95 <= 1,000 | pass |

Mark-all wall timing includes the psql client round trip, SQL execution, and
durable autocommit/commit; five warm-up samples are excluded. Its max was
385.653 ms, mean 335.622 ms, and population standard deviation 30.016 ms. The
separate cold `EXPLAIN (ANALYZE, BUFFERS, WAL)` completed in 430.479 ms with
52,367,879 WAL bytes; a warmed, correctly reset/VACUUMed statement completed in
238.953 ms. This stricter transaction-complete interpretation was used because
the architecture did not explicitly distinguish SQL-only from commit/service
latency. HTTP was not used as the gate metric; its rate-limit contract prevents a
30-request bulk benchmark and the architecture defines the target on the local
database fixture.

The original plan found the 100,000 rows in 27.428 ms but spent 1,891.794 ms in
the update, emitted 241,432,136 WAL bytes, and dirtied 103,486 buffers. Every
non-HOT row rewrote all six inbox indexes because the changed row had to leave
the partial unread index. Disposable candidates produced: no unread index at
fillfactor 100, 1,948.059 ms; fillfactor 80, 1,491.160 ms; fillfactor 70,
1,218.756 ms; fillfactor 55, 782.171 ms; and fillfactor 50, 424.053 ms. Thus the
selected fix is the first passing and least speculative candidate; SQL did not
change.

Fresh plans after the fix use the all-feed index for All and Unread traversal
(Unread removes only 50 rows to return 50), a recipient-bounded bitmap range for
exact unread count (14.080 ms), the PK for mark-one (0.170 ms), pending/aggregate
indexes for worker claim (6.011 ms), the dead-letter index-only scan (0.048 ms),
and recipient-leading uniqueness for privacy delete (39.991 ms). Materialization
insert was 3.975 ms. Actor scrub intentionally chooses a sequential scan only in
the artificial 95%-of-global actor case; an index is retained for normal
selectivity. This is local evidence, not a production SLO.

### Sustained worker throughput closure

The harness audit found that the original 136.297/s run used one actor and one
recipient, had no warm-up, included polling lag, and counted 100 pre-materialized
duplicates inside its 5,000-event numerator. Those issues did not explain away
the product cost: fresh pre-fix evidence reproduced 132.423/s, about 30,343
additional commits, and a 100-event p95 of 829.751 ms. Instrumented pre-fix
stages showed advisory locks at p50/p95 19.372/23.550 ms and total event work at
29.020/35.079 ms, with four processors active. Payload validation was only
0.008/0.027 ms. The dominant cost was nine database commands plus per-event
scope/connection churn serializing behind the shared actor/recipient lock.

Disposable experiments retained the two required durable transactions per event
and progressed from 270.649/s after an atomic CTE, to 520.600/s after persistent
lanes, and finally to a stable result after recipient-affinity lane assignment
and a one-round-trip materialization transaction. No index or schema change was
required. Final diagnostics recorded guarded start p50/p95 2.546/3.588 ms, the
complete materialization transaction 3.535/4.644 ms, total event 6.194/7.929 ms,
lane scope creation 0.026/0.127 ms, and maximum four active processors.

Each fresh PostgreSQL 16 run retained 1,000,000 processed history rows, 100,000
operational rows at measurement start, batch 100, concurrency four, 32 direct
actor/recipient pairs, 400 excluded warm-up events, 5,000 valid new inbox
inserts, 100 separately measured duplicates, and one poison event:

| Run | elapsed s | valid materializations/s | terminal outcomes/s | batch p50/p95/max ms |
|---:|---:|---:|---:|---:|
| 1 (diagnostics) | 9.201 | 543.397 | 554.374 | 154.014 / 165.286 / 182.186 |
| 2 | 9.627 | 519.359 | 529.850 | 159.365 / 167.581 / 188.773 |
| 3 | 9.656 | 517.788 | 528.248 | 160.434 / 176.961 / 192.833 |
| 4 | 9.464 | 528.345 | 539.017 | 158.391 / 174.637 / 208.587 |
| 5 | 9.665 | 517.321 | 527.770 | 159.106 / 171.778 / 189.193 |

Valid throughput mean/p50/nearest-rank p95 were 525.242/519.359/543.397/s;
population standard deviation was 9.921/s and every run exceeded 500/s. Every
run produced 5,000 distinct new source rows, suppressed 100 duplicates,
dead-lettered the poison event, and left zero available pending rows. Hot-key
comparison remains explicit: one recipient/one aggregate measured 135.760/s and
one recipient/distinct aggregates 142.056/s for 1,000 valid events. Their User
privacy lock is intentionally serial and their batch p95 values (628.480 and
618.094 ms) still pass. They are a capacity limitation, not a substitute for the
approved global gate distribution. All figures are local evidence, not a
production SLO.

After the final lease-time predicate was hardened to evaluate expiry after the
advisory wait, an additional final-binary confirmation produced 521.666 valid
materializations/s with batch p50/p95/max 158.754/167.531/177.875 ms and the
same 5,000/100/1/zero-pending correctness result.

## Known limitations and A2 handoff

The API-hosted worker now meets the approved sustained >=500 valid new
materializations/second gate at target scale in five consecutive fresh runs.
Mark-all, privacy, and sustained-worker A1 performance gates are closed, subject
to the focused/full/clean regression evidence recorded in this document.

Those blockers are closed. A2 subsequently connected the bounded transactional
producers for Comment Reply, Comment Like, creator-content Comment, Follow, and
Moderation; its implementation and evidence are recorded separately in
`NOTIFICATIONS_A2_PRODUCERS_FOUNDATION.md`. A1 itself still contains no public
producer/event-creation endpoint and did not introduce Story Like, publication
fan-out, request-thread fan-out, or frontend work.

Production launch still requires approved inbox/processed/dead-letter retention,
legal-hold applicability, dead-letter operator ownership/SLA and replay procedure,
monitoring thresholds, shared cursor-key provisioning/rotation, and distributed
rate limiting for horizontal scale.
