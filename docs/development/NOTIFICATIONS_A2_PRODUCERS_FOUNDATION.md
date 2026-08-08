# Notifications A2 Producer Foundation

## Status and scope

Notifications A2 connects the approved low-fan-out backend producers to the A1
transactional outbox. The work is local and uncommitted on
`feature/notifications-architecture`, based on backend
`345da73d1cf0475242ec1457c2a45af3bcbb8a93`. It does not add a public producer,
debug, replay, or dead-letter endpoint; frontend source; external delivery;
preferences; grouping; Story Like; Bookmark; or publication fan-out.

This document records local engineering evidence. Performance figures are not
production SLOs.

## Events and producer seams

| Event | Source transaction | Actor | Recipient | Target/source identity |
|---|---|---|---|---|
| `COMMENT_REPLY_CREATED` | `CommunityPersistence.CreateReplyAsync` | Reply author | root Comment author | Reply Comment / Reply Comment |
| `COMMENT_LIKE_CREATED` | `CommunityInteractionService.ChangeLikeAsync` | liker | Comment author | liked Comment / CommentLike relationship |
| `CREATOR_CONTENT_COMMENT_CREATED` | `CommunityPersistence.CreateRootAsync` | root Comment author | Story creator | root Comment / root Comment |
| `CREATOR_FOLLOW_CREATED` | `SocialEngagementService.FollowAsync` | follower | CreatorProfile owner | CreatorProfile / CreatorFollow relationship |
| `MODERATION_REPORT_RESOLVED` | `ModerationReportService.WorkflowAsync`, or Hide with the supplied report | system (`null`) | exact linked reporter | report / report and committed version |
| `MODERATION_VISIBILITY_CHANGED` | `ModerationActionService.HideAsync` or `RestoreAsync` | system (`null`) | affected Story/Episode/Comment/profile owner | affected target / operation ID |

Story and Episode root Comments use the same closed event type while retaining
the exact typed Story/Episode route family. Hide/Restore supports Story, Episode,
Comment, and the existing UserProfile moderation target. There is no distinct
account-moderation entity in the current domain.

Every source uses its existing scoped `NovelVerseDbContext` and explicit
PostgreSQL transaction. Source state and the typed outbox entity are flushed
before that transaction commits. Community Comment creation remains a raw SQL
source write, followed by a tracked outbox flush in the same transaction. There
is no after-commit callback, request-thread inbox insert, or independent
`SaveChanges` transaction.

## Typed contracts, payload, and routes

Application contracts are closed records:

- `ReplyCreatedNotificationEvent`
- `CommentLikeNotificationEvent`
- `CreatorContentCommentNotificationEvent`
- `CreatorFollowNotificationEvent`
- `ModerationReportResolvedNotificationEvent`
- `ModerationVisibilityChangedNotificationEvent`

They produce schema version 1 envelopes from server-derived actor, recipient,
target, source identity, and UTC occurrence time. Callers cannot submit JSON or a
recipient. The existing strict A1 serializer accepts only
`CommentNotificationPayload`, `FollowNotificationPayload`, or
`ModerationNotificationPayload`.

Comment payloads may contain only the bounded, plain-text public Story/Episode
title and a typed route descriptor built from server-owned slugs and IDs. Follow
has `{}` and deliberately has no route because there is no production creator
profile route. Moderation events are system-authored and contain only an
allow-listed outcome (`DISMISSED`, `ACTION_TAKEN`, `HIDDEN`, or `RESTORED`);
they expose no moderator identity, reason, note, report evidence, or reporter
identity. No payload contains Comment/Reply body, HTML, Markdown, arbitrary URL,
email, phone, token, IP, or cookie. A hidden actor produces a null display
snapshot. A hidden/deleted target is rendered by the A1 safe unavailable-target
projection rather than by a mutable redirecting lookup.

## Eligibility, locking, and privacy

Each producer resolves a candidate recipient, takes the existing source actor
lock, then ordered `notifications-user:{userId}` transaction advisory locks,
then its aggregate/profile/Comment locks. Under those locks it rechecks exact
ownership, an ACTIVE/nondeleted recipient, target validity, and the self rule.
Root creator Comments, Replies to one's own root Comment, self-Likes, and
self-Follows produce no intent. The underlying domains also reject self-Like and
self-Follow.

Privacy unlink uses the same Notification user lock. Therefore either a producer
commits its source+intent before unlink removes/neutralizes recipient state, or
unlink commits first and the producer's eligibility recheck suppresses the
intent. The A1 worker repeats recipient eligibility before materialization.
Actor unlink nulls actor identity and display snapshot in inbox and every outbox
state; recipient unlink deletes inbox and recipient outbox state. Producer
payloads carry no actor or recipient identity, so the A1 cleanup requires no new
payload scrubber. Repeated unlink is idempotent, and the existing deterministic
worker/unlink races continue to prove no post-unlink inbox recreation or actor
resurrection.

## Semantic dedupe

| Producer | Semantic identity | Replay/toggle result |
|---|---|---|
| Reply | type + Reply Comment ID + recipient | idempotent create replay writes one intent |
| Comment Like | type + actor + recipient + liked Comment | repeated Like writes none; Unlike writes none; re-Like remains lifetime-suppressed |
| Story/Episode root Comment | type + root Comment ID + recipient | idempotent create replay writes one intent |
| Follow | type + actor + recipient + CreatorProfile | repeated Follow writes none; Unfollow writes none; re-Follow remains lifetime-suppressed |
| Report outcome | type + report ID + recipient | one terminal transition per report; workflow replay/conflict writes none |
| Hide/Restore | type + moderation operation ID + recipient | exact operation replay writes none; inverse transition with a new operation is distinct |

Like/Follow lifetime matching intentionally ignores a recreated relationship row
ID and mutable display payload. Schema version is excluded from semantic identity.
The database dedupe constraint and A1 materializer source/dedupe constraints make
worker retry duplicate-safe. A semantic collision with different immutable
content is a conflict and rolls the source transaction back.

## Atomicity, command budgets, and observability

PostgreSQL integration evidence proves source commit plus outbox commit, raw-SQL
source rollback on outbox conflict, idempotent replay, and materialization only
after commit. A failed outbox constraint cannot leave a committed source change;
after commit, worker retry/dead-letter failure cannot reverse the source.

Thirty-sample local source measurements recorded:

| Producer | p50 ms | p95 ms | observed SQL commands (median/max) |
|---|---:|---:|---:|
| Reply | 16.910 | 21.701 | 10 / 10 |
| Comment Like | 19.916 | 25.301 | 15 / 15 |
| Story Comment | 18.025 | 21.539 | 11 / 11 |
| Episode Comment | 19.443 | 32.957 | 11 / 12 |
| Follow | 18.238 | 30.381 | 12 / 12 |
| report terminal | 30.103 | 37.248 | 8 / 8 |
| visibility Hide | 32.618 | 41.897 | 9 / 9 |

The budgets include source authorization, locks, recipient/target rechecks,
source mutation, outbox insertion, and durable commit. They contain no per-row
inbox materialization and no fan-out query. A first performance-fixture attempt
incorrectly reused the report semantic uniqueness tuple for all 30 samples; it
failed as designed and the fixture was corrected to use distinct targets. The
failure remains part of the evidence history rather than a product relaxation.

The existing million-Comment Community fixture initially reported root-create
"warm" p95 values of 188.20 and 232.05 ms. Command-stage instrumentation showed
the ten measured writes' database commands were individually bounded (maximum
4.74 ms), while nearest-rank p95 over ten samples selected the single maximum and
the fixture had not performed any write warm-up. After adding one explicitly
excluded root-create warm-up, the unchanged `<=150 ms` warm-write gate passed.
No SQL, index, durability, or production timeout was relaxed.

`NotificationTelemetry` adds one low-cardinality producer counter labelled only
by the closed event type and outcome (`written`, `duplicate_intent`,
`source_replay`, `self_suppressed`, `recipient_ineligible`, or
`source_rollback`). It records no IDs, payload, route, text, hash, or moderation
data. Existing materializer/dead-letter metrics already partition by closed event
type and redacted error class.

## Worker and performance regression

The A1 strict dispatcher/materializer accepts all six production event types at
schema version 1. Unknown type/version and invalid payload remain permanent
dead-letter failures. Recipient loss is terminal suppression; actor loss is safe
and nullable; inbox insertion and ownership-checked processed finalization remain
atomic and idempotent.

The final mixed production-event target-scale run retained 1,000,000 processed
outbox rows and 100,000 operational rows, used batch 100/concurrency four, and
materialized 5,000 valid events in 8.666 seconds:

- valid materialization: 576.984 events/s (gate `>=500`, pass)
- terminal handling: 577.269 events/s
- interval p50: 600.850 valid events/s
- batch p50/p95/max: 153.849/168.245/214.324 ms (p95 `<1s`, pass)
- duplicates suppressed: 100; poison dead-lettered: 1; available pending: 0

The current A1 synthetic control produced 593.842 valid materializations/s with
batch p50/p95/max 151.945/160.771/162.430 ms. The 30-sample privacy regression
was p50/p95/max 164.186/182.813/199.060 ms while deleting 100,000 inbox and
10,000 outbox rows and scrubbing 1,000 actor rows in each table. Mark-all retained
its approved 30-sample p95 of 379.496 ms; a fresh instrumented plan updated the
correct 100,000 rows and preserved the post-cutoff and unrelated rows. The
instrumented `EXPLAIN ANALYZE` time (498.941 ms) includes plan/WAL collection and
is not substituted for the transaction-complete gate sample.

No schema/index change or package was required for A2. Final migration count is
18 and the model has zero pending migration/drift.

## Verification and security

The focused producer suite covers Community producer creation/replay/lifetime
Like semantics, Story and Episode routes, Follow lifetime semantics, report and
Hide/Restore outcomes, self/ineligible suppression, source rollback on outbox
conflict, materialization, restricted-payload absence, and per-producer overhead.
Existing Community/Social/Moderation suites cover source concurrency and domain
state conflicts; the A1 Notifications suite covers multi-worker, retry/dead-letter,
crash replay, cursor/API contracts, and deterministic unlink/worker orderings.
Runtime OpenAPI continues to expose only the four authenticated Notification
inbox/read routes.

Final validation results:

- Release restore/build: pass, zero warnings and zero errors.
- Focused A2 producer integration: 6/6 pass; complete Notifications: 21/21 pass.
- Full backend: 246/246 pass twice consecutively (2m32s and 4m10s), skipped 0.
- Clean database: empty PostgreSQL 16, all 18 migrations from zero, actual
  Release API, five health 200 responses, vertical-slice smoke, Community/Social/
  Moderation lifecycle, Notification privacy cleanup, and deterministic cleanup
  pass. A2's PostgreSQL fixture independently proves producer/outbox/materializer
  behavior from the same zero-migrated schema.
- Runtime OpenAPI: exactly `/api/v1/notifications`, `/unread-count`,
  `/{notificationId}/read`, and `/read-all`; no producer/outbox/replay path.
- EF migration/model state: 18 applied, zero pending and zero model drift.
- NuGet direct/transitive vulnerability scan: no known vulnerable package from
  the configured sources.
- Development Release API and frontend restored healthy; five API health checks,
  the three frontend routes, and the vertical-slice smoke returned success.

Before the consecutive passes, clean-proof assertions were corrected to verify
exact final scrub/delete invariants without assuming whether the live worker had
already materialized a Follow event. One earlier full run also timed out while a
1.1-million-row disposable privacy container left by a sandbox-killed command
was consuming I/O; the exact orphan was removed and subsequent runs began from a
clean Docker state. Neither issue changed production behavior or a gate.

Security review found no Critical, High, Medium, or Low finding. The implementation
does not accept actor/recipient authority from a Notification caller, expose a
producer surface, materialize on request threads, weaken durability, or log
sensitive data. Unique semantic identity controls replay/toggle spam; ordered
locks control producer/privacy races; strict payload/route validation controls
stored-XSS and route injection; and worker eligibility controls post-commit
privacy changes.

Informational production launch dependencies remain: retention/legal-hold policy,
dead-letter operator ownership and replay procedure, monitoring thresholds,
shared cursor-key provisioning/rotation, and distributed rate limiting for a
horizontally scaled API.

## Frontend B handoff

Frontend source was not changed. Notifications B may implement the authenticated
bell, feed/page, polling, signed-cursor pagination, exact unread reconciliation,
mark-one/mark-all interactions, unavailable-target states, accessibility, session
isolation, and real-stack flows against the already approved four A1 APIs. It
must not add a client recipient/UserId authority or assume realtime delivery.
