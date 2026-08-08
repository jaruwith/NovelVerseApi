# Notifications Architecture

- Status: Accepted for implementation after independent architecture review
- Baseline: `v1.3.0-alpha.1`
- Scope: Notifications v1 architecture; A1 delivery core and A2 backend producers are implemented locally and remain uncommitted
- Related decisions: [Delivery model ADR](adr/ADR_NOTIFICATIONS_DELIVERY_MODEL.md), [Outbox and worker ADR](adr/ADR_NOTIFICATIONS_OUTBOX_AND_WORKER.md), [Read state and pagination ADR](adr/ADR_NOTIFICATIONS_READ_STATE_AND_PAGINATION.md)

## Purpose and boundaries

Notifications v1 provides a private, authenticated, in-app inbox for a small set
of useful, low-fan-out events. It does not turn every mutation into a message and
does not add email, SMS, web/mobile push, realtime transport, user preferences,
or a public activity feed. PostgreSQL remains the source of truth.

The architecture deliberately challenges two parts of the initial proposal:

1. an outbox write is part of the originating transaction, so failure to persist
   a required outbox event **does roll back** that mutation; otherwise an accepted
   mutation could silently lose its promised notification;
2. only materialization after the outbox transaction is failure-isolated. Worker
   failure never reverses a committed Story, Episode, Community, Social, or
   Moderation mutation.

Snapshots make an event's meaning stable, but current recipient eligibility and
privacy rules are rechecked before materialization. Snapshots never contain a
Comment body, report evidence, moderator note/reason, token, email, or arbitrary
caller-provided route.

## Existing foundations and seams

The A1 implementation now provides the PostgreSQL outbox/inbox, leased worker,
read APIs, signed cursor, and privacy cleanup described here. A2 connects only
the bounded producers listed below. Preferences, external delivery, realtime
transport, and a public event/replay surface remain absent.

The following real transaction seams are extended during implementation:

| Source | Existing transaction | Notification seam |
|---|---|---|
| Root/Reply Comment | `CommunityPersistence` | persist one direct-recipient event after the committed create projection is known |
| Comment Like | `CommunityInteractionService` | emit only when a Like relationship is newly inserted |
| Creator Follow | `SocialEngagementService` | emit only when a Follow relationship is newly inserted |
| Report workflow | `ModerationReportService` through `ModerationRepository` | emit only for a terminal report transition |
| Hide/Restore | `ModerationActionService` through `ModerationRepository` | emit a public-safe target-owner outcome in the audited operation transaction |
| Privacy unlink | `SocialPrivacyService` | scrub actor state and remove recipient state under the shared privacy boundary |

Story/Episode publication services, Story Like, Bookmark, Reader State, and
Engagement remain unchanged by v1 because their candidate events are deferred or
excluded below.

All selected producers already own an explicit PostgreSQL transaction and the
same scoped `NovelVerseDbContext`, so no producer is structurally blocked. The
implementation does require bounded changes inside those existing transactions:

- root/Reply creation currently commits raw SQL without `SaveChanges`; it must
  insert the outbox row explicitly or flush the tracked row before commit, and
  it must distinguish a first insert from an idempotent replay;
- Reply creation must project the locked root author's User ID in addition to
  the existing Story creator projection;
- Like and Follow must add intent only when the relationship is newly inserted;
- moderation repository transactions may add both a report-outcome event and a
  visibility-outcome event before their existing final `SaveChanges`;
- publication unit-of-work transactions remain valid future seams but are not
  Notification producers in v1.

These are expected Notifications A1/A2 integration changes, not new standalone
transactions or after-commit callbacks.

## Exact v1 event scope

All recipients are resolved and checked in the originating transaction. Every
included event has at most one recipient.

Recipient eligibility means a still-linked User with `Status = ACTIVE` and no
deletion boundary. A visible public profile is required only when the source
domain already requires it (for example Follow target); it is not required to
receive a private moderation or Comment outcome. Ineligible/self recipients
produce no source intent. The worker rechecks the same account boundary and
records `SUPPRESSED` if eligibility was lost after commit; later reactivation
does not resurrect a suppressed event.

| Internal event type | Actor | Recipient | Target | Origin | Self rule | Decision |
|---|---|---|---|---|---|---|
| `COMMENT_REPLY_CREATED` | Reply author | active linked author of the root Comment | new Reply and its discussion route | Reply create transaction | suppress when equal | Include |
| `COMMENT_LIKE_CREATED` | liker | active linked Comment author | liked Comment | first lifetime Like relationship insert transaction | self-Like is already rejected; suppress defensively | Include |
| `CREATOR_CONTENT_COMMENT_CREATED` | root Comment author | active owner of the Story, including an Episode's owning Story | root Comment and Story/Episode route | root Comment create transaction | suppress creator commenting on own content | Include |
| `CREATOR_FOLLOW_CREATED` | follower | active owner of the followed CreatorProfile | CreatorProfile | first lifetime Follow relationship insert transaction | self-Follow is already rejected; suppress defensively | Include |
| `MODERATION_REPORT_RESOLVED` | system (`null`) | still-linked reporter | ModerationReport and safe target route if still eligible | terminal workflow transaction | not suppressed | Include |
| `MODERATION_VISIBILITY_CHANGED` | system (`null`) | still-linked owner/author of Story, Episode, Comment, or affected profile/account | moderated target | replay-safe Hide/Restore transaction | not suppressed; moderator identity is never projected | Include |

`MODERATION_REPORT_RESOLVED` covers only `DISMISSED` and `ACTION_TAKEN` terminal
states. Starting review, assigning a moderator, or receiving a report does not
notify. `MODERATION_VISIBILITY_CHANGED` covers `HIDDEN` and `RESTORED`; an
author-deleted or privacy-unlinked target produces no resurrected content or
identity. A reporter who is also the affected author can receive the two distinct
outcomes because they answer different authorized questions.

Each `ModerationReport` belongs to one reporter. A workflow transition emits at
most one report-outcome event for that exact report; multiple reporters are not
resolved or fanned out together. If a Hide action also transitions its supplied
`ReportId` to `ACTION_TAKEN`, that one transaction emits two direct-recipient
events: one to that report's linked reporter and one to the affected owner. Other
open reports remain open until separately resolved. A new report submitted after
an earlier terminal report has a new Report ID and may later produce its own
outcome.

A successful Hide/Restore transition emits one visibility event keyed by its
moderation operation ID. Exact operation replay emits nothing new; a state
conflict emits nothing; a later inverse transition requires a new operation ID
and intentionally creates a new Notification. Moderator ownership of the target
does not suppress this system-authored outcome.

## Deferred and excluded candidates

| Candidate | Decision | Reason |
|---|---|---|
| Story Like | Defer | potentially noisy; needs aggregation/preferences before exposing it |
| New Episode for followers/readers | Defer | high fan-out requires a separate bounded fan-out and preference decision |
| Story publication | Exclude from v1 | its only immediate recipient is normally the publishing actor; follower delivery is the deferred New Episode/publication case |
| Bookmark | Exclude permanently as a notification trigger | private self-action with no other recipient |
| Reading progress/history/engagement | Exclude permanently as notification triggers | self-owned utility/telemetry, not interpersonal events |
| Like removal, Unlike, Unfollow | Exclude | undo does not retract or create inbox history |
| Comment edit/delete | Exclude | creation is the semantic notification; edits must not generate duplicates |
| Report received/queue assignment | Exclude | the moderator queue is the operational surface |
| Email, web/mobile push, SMS | Defer | provider, consent, address privacy, bounce, cross-channel dedupe, and operational policy are absent |
| SSE, SignalR, WebSocket | Defer | authenticated polling is sufficient at current scale |

## Channel decision

V1 is in-app only. This avoids collecting delivery addresses or device tokens,
provider-specific consent and bounce handling, external retry dependencies, and
cross-channel deduplication. No speculative channel/provider interface is added.
Future channels consume the same processed, versioned internal event boundary
only after separate consent, preference, retention, and operations ADRs.

## Transaction and delivery flow

1. The application derives the JWT actor and makes a read-only candidate-recipient
   lookup; that lookup is never trusted without the later recheck.
2. Inside the existing source transaction it acquires the source service's
   established actor lock, then `notifications-user:{userId}` advisory locks for
   the distinct actor/recipient candidates in ascending UUID order, then existing
   aggregate/profile/Comment row locks. It reloads recipient ownership and
   eligibility under those locks. Privacy unlink uses the same hierarchy:
   existing social/community actor locks, the Notification User lock, then
   ordered profile/Comment rows. No path may acquire a Notification User lock
   after an aggregate row and then wait on a User lock.
3. It validates the domain mutation, target, recipient eligibility, and self rule.
4. Domain state and the bounded event intents are saved in the same PostgreSQL
   transaction. A normal source writes zero or one event; a moderation Hide that
   also resolves its supplied report may write exactly two. Every event still has
   one recipient. Idempotent command/operation replay writes no second domain row
   or event.
5. The API returns after commit; it does not call a worker or external channel.
6. An API-hosted background processor leases pending rows with
   `FOR UPDATE SKIP LOCKED`, validates their schema, rechecks current delivery
   eligibility, and materializes at most one Notification.
7. Notification insert and outbox completion occur in one worker transaction.
   Unique constraints make an uncertain commit/retry duplicate-safe.

No request-thread fan-out or notification insert occurs outside the transaction
that establishes the source fact.

## Internal event contract

Every v1 event contains these typed fields:

| Field | Rule |
|---|---|
| `Id` | server UUID; becomes `SourceEventId` on materialization |
| `EventType` | closed v1 enum from the included table |
| `SchemaVersion` | positive integer; v1 is `1`; unknown versions dead-letter |
| `OccurredAt` | source transaction UTC time |
| `ActorUserId` | nullable restrictive FK; deliberately null for moderation events |
| `ActorDisplaySnapshot` | nullable, NFC plain text, maximum 100 scalars; scrubbed on unlink |
| `RecipientUserId` | required restrictive FK resolved in the source transaction |
| `TargetType` / `TargetId` | closed target enum and stable UUID |
| `SourceAggregateType` / `SourceAggregateId` | aggregate that owns ordering and replay meaning |
| `SourceAggregateVersion` | positive version/sequence; immutable creates use `1` |
| `DeduplicationKey` | exactly 32 bytes, server SHA-256 over canonical semantic inputs |
| `Payload` | versioned allow-listed JSON object, maximum 4 KiB UTF-8 |

Payload schemas may contain only a public-safe target title snapshot, typed route
segments, and an allow-listed outcome code. They cannot contain body text,
spoiler content, profile biography, report category/evidence, moderation note or
reason, reporter/moderator identity, email, token, IP, cookie, or arbitrary JSON.
Unknown properties or enum values are permanent contract failures.

The closed `TargetType` values are `COMMENT`, `STORY`, `EPISODE`,
`CREATOR_PROFILE`, `USER_PROFILE`, and `MODERATION_REPORT`. Each v1 schema has
an exact source identity and payload; none accepts an extension-data bag:

| Event type | Source aggregate/version | Target identity | V1 payload |
|---|---|---|---|
| `COMMENT_REPLY_CREATED` | Reply Comment ID / `1` | Reply Comment ID | bounded Story/Episode title and typed route segments to the root discussion |
| `COMMENT_LIKE_CREATED` | CommentLike relationship ID / `1` | liked Comment ID | bounded Story/Episode title and typed route segments to the Comment |
| `CREATOR_CONTENT_COMMENT_CREATED` | root Comment ID / `1` | root Comment ID | bounded Story/Episode title and typed route segments to the root Comment |
| `CREATOR_FOLLOW_CREATED` | CreatorFollow relationship ID / `1` | CreatorProfile ID | no route in v1; bounded public-safe follower display only |
| `MODERATION_REPORT_RESOLVED` | ModerationReport ID / committed report version | ModerationReport ID | `DISMISSED` or `ACTION_TAKEN`, plus an optional currently safe target route |
| `MODERATION_VISIBILITY_CHANGED` | moderation operation ID / `1` | moderated target ID and its matching target type | `HIDDEN` or `RESTORED`, plus an optional currently safe target route |

Typed route segments are normalized raw slugs/IDs, never a caller-supplied URL.
The serializer and worker both validate the event-type-specific schema. Adding a
field or enum value requires a new positive schema version and compatibility
test; existing schema `1` is never reinterpreted. Schema version is deliberately
excluded from the semantic dedupe inputs: migrating or replaying the same fact
under a compatible newer schema must not create a second recipient Notification.

There is no real production follower-profile route at this baseline; the existing
`/creator/{username}` surface is legacy/mock. Follow Notifications therefore
have `TargetRouteSnapshot = null` and must not link to that surface. A future real
profile route requires its own validated route-family addition.

Recipient resolution occurs in the source transaction for all v1 events. A
future high-fan-out publication design must introduce a separate fan-out stage;
workers must not reinterpret a v1 event as a recipient query.

## Outbox model

`notification_outbox_events` is owned by the Notifications infrastructure and
mapped through the existing DbContext. Required columns are:

- contract fields above;
- `AvailableAt`, `AttemptCount`, `LockedBy`, `LockedUntil`;
- nullable `ProcessedAt`, `DeadLetteredAt`, `ProcessingOutcome`;
- nullable allow-listed `LastErrorCode` and `LastErrorAt`.

Database invariants:

- primary key `Id` and unique `DeduplicationKey`;
- exact 32-byte dedupe check and payload object/4 KiB checks;
- positive schema/aggregate versions and nonnegative attempts;
- `OccurredAt <= AvailableAt`; terminal/error timestamps cannot precede
  `OccurredAt`;
- pending rows have null `ProcessedAt`, `DeadLetteredAt`, and outcome; processed
  rows have `ProcessedAt` plus `MATERIALIZED|SUPPRESSED`, null dead-letter and no
  lease; dead letters have `DeadLetteredAt`, null processed/outcome and no lease;
- locks require both `LockedBy` and `LockedUntil`, and terminal rows cannot be
  leased;
- restrictive User FKs; privacy cleanup is explicit, never cascade data loss;
- processed/suppressed/dead-letter states cannot return to pending except through
  a separately authorized operational replay.

`ProcessingOutcome` is `MATERIALIZED` or `SUPPRESSED`. Suppression is a successful
terminal outcome for a now-ineligible recipient, self relationship, unavailable
target, or privacy boundary; it is not a retryable error.

A unique-hash conflict is accepted as equivalent only after the existing row's
event type, recipient, target, source aggregate, and canonical semantic inputs
match. A different canonical identity with the same 32-byte hash is an integrity
failure that rolls back the source mutation; it is never treated as replay.

## Recipient Notification model

V1 uses one immutable content row per recipient/event. It does not group or
rewrite multiple actors into one row.

| Field | Rule |
|---|---|
| `Id` | server UUID primary key |
| `RecipientUserId` | required restrictive FK; never public |
| `Type` | closed public-safe Notification enum |
| `ActorUserId` | nullable restrictive FK; never serialized |
| `ActorDisplaySnapshot` | nullable NFC plain text, maximum 100 Unicode scalars; becomes generic after unlink |
| `TargetType` / `TargetId` | typed stable identity; target ID is not exposed directly |
| `TargetTitleSnapshot` | nullable NFC plain text, maximum 200 Unicode scalars; no body content |
| `TargetRouteSnapshot` | nullable server-built relative application route, maximum 512 characters |
| `OutcomeCode` | nullable closed enum for moderation/report outcomes |
| `CreatedAt` | source occurrence time, not worker completion time |
| `ReadAt` | nullable UTC server time; null means unread |
| `SourceEventId` | unique immutable event identity |
| `DeduplicationKey` | exactly 32 bytes; unique with recipient |

There is no mutable unread counter, HTML body, arbitrary message, group key,
dismiss/delete state, or Notification version in v1. Content is immutable and
read updates are idempotent recipient-scoped updates, so optimistic versioning
adds no value. `SourceEventId` deliberately has no FK to the outbox because
processed outbox and recipient inbox retention are independent; uniqueness still
proves materialization identity.

Database checks require a closed Notification/target/outcome combination,
exactly 32 bytes for `DeduplicationKey`, bounded NFC snapshots, a valid relative
route shape when present, and `ReadAt >= CreatedAt` when read. Moderation and
report types require their matching outcome; interpersonal types require no
outcome. A nullable actor is valid only for a system event or after the explicit
privacy-scrub path. These checks complement, rather than replace, the strict
event and response parsers.

Snapshot normalization rejects lone surrogates, bidi overrides and disallowed
control characters using the same plain-text safety boundary as Community.
`TargetId` is a nonpublic polymorphic reference rather than a cascading FK, so it
can remain stable after target deletion; only recipient/actor User references
participate in privacy cleanup. `MaterializedAt` is unnecessary in the inbox:
outbox `ProcessedAt` supplies worker-latency evidence while retained, and user
ordering always uses source `CreatedAt`/`OccurredAt`.

Routes are created only by server route builders from validated typed segments.
They must be relative, reject control characters, schemes and protocol-relative
forms, and be cleared when privacy unlink makes them actor-identifying. Target
navigation can still end in the existing generic 404 concealment after later
hide/delete; the feed does not live-join mutable content to reveal why.

The only v1 route families are the real Story route
`/stories/{creatorSlug}/{storySlug}`, its optional `#comment-{uuid}` anchor, and
the three real Episode readers `/read-novel/...`, `/read-comic/...`, and
`/watch-video/...` with the same creator/story/episode segment order and optional
Comment anchor. The public DTO has no `targetId` field; a public Comment UUID may
appear only in the validated anchor. Profile, admin, moderator, arbitrary query,
and absolute URL families are rejected.

## Fan-out and self rules

V1 has a hard architectural maximum of one recipient per outbox event. This
makes source transactions, worker materialization, and privacy locks bounded.
No fan-out table or checkpoint is needed. Publication-to-followers is deferred
until a later ADR defines batch fan-out, recipient snapshot/checkpoints,
preference filtering, and high-follower load behavior.

Community and Social events suppress `ActorUserId == RecipientUserId` on the
server. Moderator/system events use a null public actor and are delivered even
when the human moderator also owns the affected target, because they communicate
an authoritative state outcome. Deleted/anonymized actors render as
`NovelVerse member`. Grouped multi-actor notifications do not exist in v1.

## Deduplication rules

Keys are canonical binary inputs, never display text:

| Event | Canonical semantic key |
|---|---|
| Reply | type + Reply Comment ID + recipient ID |
| Comment Like | type + Comment ID + liker ID + recipient ID |
| Creator Comment | type + root Comment ID + recipient ID |
| Follow | type + follower ID + CreatorProfile ID + recipient ID |
| Report terminal outcome | type + Report ID + terminal status + recipient ID |
| Moderation visibility | type + moderation operation ID + target type/ID + recipient ID |

Repeated create/idempotency or moderation-operation replay uses the same key.
Unlike/Unfollow does not retract a Notification. Re-Like or re-Follow by the same
actor after removal reuses the lifetime semantic key and does not create toggle
spam. An edit never changes the original event.

For Like and Follow, finding an equivalent lifetime outbox key is an intentional
`ALREADY_NOTIFIED` producer outcome, not a source-command conflict: the newly
recreated relationship commits, no new outbox row is written, and the prior
Notification remains. This path must compare the canonical stored identity as
described above. It is the only non-replay source mutation allowed to succeed
without a new intent for an otherwise included event.

The outbox unique key prevents duplicate source events; unique Notification
`SourceEventId` and `(RecipientUserId, DeduplicationKey)` prevent duplicate
materialization even after uncertain worker commits.

## Ordering and guarantees

- source event persistence is atomic with its domain mutation;
- processing and inbox materialization are at least once, not exactly once;
- one Notification is observable because database uniqueness absorbs retries;
- global ordering is not guaranteed;
- worker claim logic blocks a later nonterminal event for the same aggregate
  while an earlier aggregate version is pending or leased;
- immutable one-off aggregates use sequence `1`; moderation uses its committed
  target/report version;
- feed order is `CreatedAt DESC, Id DESC`, so a delayed older event is inserted
  at its source time rather than pretending to be newest;
- a dead-lettered event is terminal and unblocks later aggregate versions;
- manual replay is operational and duplicate-safe.

## Worker architecture

V1 runs a dedicated `BackgroundService` inside every normal API deployment. It
is disabled only by an explicit test/design-time option; a non-test API fails
startup if the worker or required options are absent. The worker logic belongs
behind an application/infrastructure boundary so it can move to a separate
Worker Service without changing event or inbox schemas. PostgreSQL leases make
multiple API instances safe. All clocks come from injected `TimeProvider` and
PostgreSQL UTC values so lease/retry behavior is deterministic in tests.

Provisional configurable defaults:

- empty poll interval: 2 seconds with jitter;
- claim batch maximum: 100; processing concurrency: 4;
- lease: 30 seconds; owned queued/in-flight rows are renewed every 10 seconds;
- retry schedule: 5 seconds, 30 seconds, 2 minutes, 10 minutes, 1 hour, then
  hourly; maximum 8 attempts;
- invalid type/schema/payload: immediate dead-letter;
- transient database/cancellation faults: retry until cap;
- graceful shutdown stops claims, completes/cancels bounded in-flight work, and
  leaves leases recoverable.

Eight attempts means eight guarded processing starts including the initial
immediate start. Failures 1-5 schedule 5 seconds, 30 seconds, 2 minutes,
10 minutes, and 1 hour; failures 6-7 schedule one hour; failure 8 dead-letters.
Unknown type/schema/payload dead-letters on its first started attempt. Current
recipient/target ineligibility is a successful `SUPPRESSED` outcome, not a failed
attempt. These are provisional configurable operational defaults; changing the
maximum or schedule requires configuration validation and evidence, not an event
contract version.

Claiming uses a short transaction and `FOR UPDATE SKIP LOCKED`, writes owner and
lease with an ownership token, then commits before acquiring recipient/actor
locks. Claiming does not increment `AttemptCount`. A queued row whose lease
cannot be renewed is abandoned locally; it is never processed under stale
ownership.

Immediately before materialization, a guarded start transaction verifies
`LockedBy`/ownership token and unexpired lease, increments `AttemptCount`, and
extends the lease. A separate materialization transaction again verifies
ownership, acquires Notification User locks in ascending UUID order, reloads and
rechecks the event, inserts the Notification or suppression result, sets
`ProcessedAt`, and clears the lease atomically. A failure update is likewise
ownership-guarded, records the safe error code/next `AvailableAt` or dead-letter
state, and clears the lease.
This avoids a row-lock/User-lock inversion with privacy unlink. Each event uses
its own materialization transaction so poison data does not fail a whole batch.

Crash after materialization but before an observed completion is harmless:
materialization and `ProcessedAt` commit together; an uncertain retry sees the
unique keys. A crash after guarded start consumes that attempt; after an eighth
started attempt, an expired lease is dead-lettered by recovery rather than
starting a ninth. A database outage before a claim/start commit consumes no
attempt; an outage after start is recovered through lease expiry. No public
manual-replay endpoint exists. An operations-only replay command must validate
the contract, record an operation ID and safe reason code, clear terminal fields
atomically, and never log payload or personal text.

## Privacy, account deletion, and lifecycle

All source transactions and worker processing share the
`notifications-user:{userId}` advisory boundary with account
ineligibility/unlink. Account deletion marks the User mutation-ineligible before
cleanup. `SocialPrivacyService` must extend its existing order to social actor,
Community actor, Notification User, ordered owned profiles, then ordered authored
Comments; source transactions follow the hierarchy defined above. Coordinated
PostgreSQL tests must cover both source/worker-first and unlink-first orderings.

Actor unlink:

- nulls actor FKs and display snapshots in pending/processed outbox and inbox;
- clears an actor-profile route snapshot;
- retains a neutral, useful recipient Notification where allowed;
- cannot restore Comment bodies, report evidence, or Likes.

Recipient unlink:

- deletes all recipient Notification rows and pending, processed, and dead-letter
  outbox rows addressed to that recipient before physical account deletion;
- preserves only nonidentifying low-cardinality metrics;
- makes waiting workers suppress or observe the missing/ineligible recipient;
- is idempotent and race-tested against source writes and worker materialization.

Processed/dead-letter outbox rows are ordinary delivery operations, not safety
evidence or moderation audit. Deleting recipient-addressed rows intentionally
loses per-event delivery diagnostics at unlink; only nonidentifying aggregate
metrics remain. Restricted report evidence and moderation audits stay in their
existing protected stores. This accepted operational loss is required to avoid
indefinite recipient identity retention while retention policy is unresolved.

Target hide/delete does not delete inbox history or expose a reason. Navigation
uses existing generic concealment. Author deletion/privacy unlink removes body
and actor projection independently. Restricted evidence, moderator identity,
internal note, and moderation reason never enter either Notifications table.

## Read APIs and state

All routes require a valid JWT recipient whose User is `ACTIVE` and not deleted;
a public profile is not required to read one's private inbox. They accept no User
ID:

| Route | Contract |
|---|---|
| `GET /api/v1/notifications` | keyset page; `filter=ALL|UNREAD`; default 20, maximum 50 |
| `GET /api/v1/notifications/unread-count` | exact derived `long` count; no stored counter |
| `PUT /api/v1/notifications/{notificationId}/read` | idempotent 204; concealed 404 for another recipient/missing ID |
| `PUT /api/v1/notifications/read-all` | idempotent 204; one set-based update over rows visible to the statement |

There is no DELETE/dismiss route in v1. Feed responses expose `id`, `type`, a
nullable safe actor display projection, target title/relative route, outcome,
`createdAt`, and `readAt`; they expose no actor/recipient User ID, report evidence,
moderator identity, or arbitrary message body. Responses are `Cache-Control:
private, no-store` and capped below 128 KiB.

The public `type` enum uses the six internal event names. An item is
`{ id, type, actorDisplayName, targetTitle, targetRoute, outcome, createdAt,
readAt }`; nullable fields are explicit JSON `null`, never omitted conditionally.
The page is `{ items, nextCursor }`, and unread count is `{ unreadCount }` with a
nonnegative 64-bit value. Mutation success has no response body. No raw event
payload, target ID, source event ID, aggregate identity, or dedupe key is public.

Expected statuses are 200/204, 400 for malformed filter/cursor, 401 for missing or
invalid credentials, 403 for an ineligible account, concealed 404 for an item
mutation, 429 with `Retry-After`, 500, and 504 for the dedicated two-second
Notifications request-timeout policy, all as Problem Details. The timeout covers
feed/count/mark database work, propagates cancellation, and performs no retry in
the API. OpenAPI and CORS expose the actual statuses and `Retry-After`. Reads
never fall back to anonymous.

## Pagination and indexes

The canonical versioned Base64URL cursor binds cursor version, key ID, filter,
page size, `CreatedAt`, `Id`, and a nonreversible recipient binding. It is
HMAC-SHA-256-authenticated with a deployment-shared Notifications cursor key;
raw User IDs are not encoded. The key ring has one current key and bounded
previous verification keys. Key IDs and the entire canonical payload are covered
by the MAC; labeled HMAC derivation separates cursor-MAC and recipient-binding
subkeys, and verification uses constant-time comparison. Keys are at least 32
random bytes, supplied outside source control, never logged, and validated at
startup on every instance. Noncanonical, unknown-key, wrong-recipient,
changed-filter, or tampered cursors return 400.

V1 cursors have no independent time expiry; feed mutation and policy-neutral
retention already make them best-effort traversal positions. Removing a previous
key intentionally invalidates its cursors with 400, after which the client may
explicitly restart at the first page. Development/test keys permit implementation
and clean proof, but shared production key-ring provisioning/rotation remains a
launch gate.

Constraint-required or query-justified indexes:

- Notification `(recipient_user_id, created_at DESC, id DESC)`;
- no `ReadAt IS NULL` partial index: measured A1 closure evidence found that
  removing 100,000 rows from such an index on mark-all prevented HOT updates and
  produced excessive index/WAL write amplification. The recipient-leading
  all-feed and uniqueness indexes keep unread feed/count/mark-all bounded to one
  recipient, while Notifications table `fillfactor = 50` reserves room for the
  read-state HOT update;
- unique `source_event_id` and unique `(recipient_user_id, deduplication_key)`;
- actor-leading index for privacy scrub and target-leading index only if measured
  lifecycle cleanup requires it;
- outbox unique `deduplication_key`;
- partial pending `(available_at, occurred_at, id)` and lease-expiry index for
  nonprocessed/non-dead rows;
- partial dead-letter `(dead_lettered_at DESC, id DESC)` for bounded operations
  inspection/replay selection;
- `(source_aggregate_type, source_aggregate_id, source_aggregate_version)` for
  ordering checks;
- recipient/actor indexes for privacy cleanup.

Optional indexes require fresh PostgreSQL EXPLAIN evidence. Feed and unread count
are each exactly one SQL command after serialization; mark-one and mark-all are
one set-based update each. No lazy loading or per-row target query is allowed.
All four public operations use the two-second request budget and database command
cancellation. Mark-all remains one recipient-indexed statement over its statement
snapshot; its 100,000-row evidence bound is a current-stage measured limit, not a
claim that an unresolved indefinite-retention inbox can never grow larger.

## Rate limits

Provisional configurable, JWT-recipient-partitioned, zero-queue defaults:

- feed: 60 requests/minute;
- unread count: 120 requests/minute;
- mark one: 60 requests/minute;
- mark all: 10 requests/minute.

Rejection returns 429 Problem Details and `Retry-After` without side effects.
Internal worker polling is not routed through public actor policies. An eventual
manual replay surface uses a separate operator policy and audit, never these
recipient buckets. Process-local limiter limitations remain documented for
horizontal deployment. Notification policies partition only by authenticated JWT
subject—never IP, cookie, route ID, or caller input—and incompatible operations do
not share a bucket. The implementation must use a limiter/partition registry with
documented idle eviction after a full bucket is inactive and an executable bounded-
memory test; an unbounded per-subject dictionary is not acceptable.

## Security threat controls

| Risk | Control |
|---|---|
| IDOR/forged recipient | recipient comes only from JWT and every query/update includes it |
| Actor spoofing | actor comes from committed source transaction, never request payload |
| Cross-user/session state | private no-store responses, session generation, cancellation, no shared browser cache |
| Unsafe route/XSS | typed server route builder; plain-text snapshots; no HTML/Markdown |
| Private body/evidence leakage | contract allowlist and payload-size/schema validation |
| Duplicate/replay | three database uniqueness boundaries and operation-aware keys |
| Outbox poisoning | closed event/version schemas, bounded payload, per-event isolation, dead-letter |
| Worker privilege | least-privilege application database role; no public replay route |
| Fan-out abuse | exactly one resolved recipient per v1 event |
| Account/target races | deterministic User locks, eligibility recheck, generic concealment |
| Unbounded reads/count inference | page caps, recipient predicates, recipient-leading indexes, rate limits |
| Sensitive logging | log IDs/types/outcomes only; never payload, display text, routes, notes, or tokens |

## Observability

Low-cardinality metrics are outbox pending/retry/leased/dead counts and oldest
available age by state; processed, duplicate/equivalent-intent, recipient/target/
self suppression, lease-expiry recovery, invalid-schema dead-letter and privacy-
cleanup counts by event type/outcome; materialization duration; fan-out count
(always zero/one per event in v1); feed/unread latency; response size; mark-one/
mark-all outcomes and affected-row histogram; polling 429 rate; and cursor failure
reason class. Logs contain event type, schema, safe error classification, outcome,
attempt and duration; event IDs may be correlation fields but User IDs, display
snapshots, payload, routes, JWTs, moderator notes and raw exception/SQL messages
are excluded. SQLSTATE/error classes may be mapped to an allow-listed code before
logging; unrestricted exception text is not an operations shortcut.

Alerts cover sustained oldest-pending age, pending growth, retry ratio,
dead-letter creation, lease expiry churn, worker not running, feed/unread latency,
and response cap violations. Thresholds are operational configuration, not
invented production SLOs.

## Performance evidence plan

The opt-in PostgreSQL fixture contains 100,000 Notifications for one User,
1,000,000 globally, 1,000,000 processed outbox rows, 100,000 mixed pending/retry/
dead-letter rows, mixed read state, hidden/deleted targets, and anonymized actors.
Because high-fan-out publication is deferred, its fixture proves rejection from
the v1 producer rather than materializing followers.

Local evidence targets, not production SLOs, measured after warm-up with at least
100 samples for point/read operations and 30 batches for bulk operations:

- warm 50-item feed p50 <= 40 ms and p95 <= 100 ms;
- exact unread count p50 <= 25 ms and p95 <= 75 ms;
- mark-one p95 <= 75 ms;
- mark-all p95 <= 500 ms with at most 100,000 affected rows in the evidence case;
- worker claim of 100 p95 <= 100 ms, end-to-end 100-event batch p95 <= 1 second,
  and sustained >= 500 simple materializations/second;
- actor or recipient privacy cleanup over 100,000 affected inbox/outbox rows
  p95 <= 2 seconds in the dedicated maintenance transaction;
- 50-row dead-letter lookup p95 <= 100 ms against 100,000 mixed operational rows;
- maximum page response < 128 KiB;
- exactly one SQL command after serialization for feed, count, mark-one and
  mark-all; one claim command plus bounded guarded start/finalization commands per
  event; no serialization query;
- no global sequential scan or unbounded fan-out transaction.

For the sustained worker gate, a simple materialization is a valid event that
creates one new inbox row and reaches `MATERIALIZED`; warm-up, an already-present
idempotent duplicate, suppression, retry, and dead-letter outcomes are reported
separately and are not numerator substitutions. The approved global fixture uses
5,000 events with distinct aggregates distributed evenly across 32 direct
actor/recipient pairs, batch 100, concurrency four, after a separate 400-event
warm-up, and requires five independent disposable-database runs. Wall timing
starts only after the workload is made available and stops after all 5,000 valid
rows are terminal. Single-recipient and single-aggregate hot-key results are
reported separately because the required Notification User privacy lock
intentionally serializes them; they cannot be used in place of the global gate.
This is local evidence, not a production SLO or a promise of unbounded per-User
write throughput.

The 100,000-row mark-all/privacy cases are the objective current-stage evidence
ceiling. Larger retained per-recipient datasets are an explicit production-risk
input to the unresolved retention policy rather than an inflated local guarantee.

## Validation plan

Backend tests cover migration constraints, source/outbox atomicity, every trigger
and exclusion, self suppression, command replay, worker retries/dead-letter,
multi-worker `SKIP LOCKED`, aggregate ordering, uncertain commit replay, recipient
isolation, pagination/cursors, exact unread count, mark one/all, privacy races,
deleted/hidden targets, moderation wording, OpenAPI, command counts, migration
from zero, clean-database Release proof, and target scale.

High-risk coordinated cases explicitly include source rollback with no intent;
source commit with intent; first create versus idempotent replay; lifetime
Like/Follow recreation with `ALREADY_NOTIFIED`; hash collision mismatch; two-event
Hide/report commit; one-report-per-reporter terminal outcomes; claim/lease expiry
before and after guarded start; crash/uncertain commit; eighth-attempt recovery;
invalid schema isolation; two workers claiming disjoint rows; worker/source versus
recipient unlink in both orderings; mark-all statement snapshot versus a new row;
cursor key rotation/tamper; two-second cancellation/504; route allowlist; and no
Notification from every deferred/excluded source.

Real-stack Browser E2E uses two users and a moderator to prove Reply, Comment
Like, creator Comment, Follow, report outcome and moderation outcome; badge/read
state across reload; mark all; target concealment; privacy unlink; account switch;
duplicate-safe retry; and no mock fallback. It also proves Story Like, Bookmark,
Reader progress, and Episode publication create no v1 Notification.

## Delivery packages

1. **Notifications A1 — delivery core:** outbox/Notification schema, worker,
   feed/read APIs, rate limits, privacy unlink for both tables, OpenAPI,
   clean-database, multi-worker, crash/replay and privacy-race proof. Worker
   idempotency and privacy are definition-of-done, not deferred.
2. **Notifications A2 — producer/moderation completion:** Reply, Like, creator
   Comment, Follow, report outcome and visibility outcome producers; lifetime dedupe;
   exact multi-report semantics; moderation/privacy concurrency; and cumulative
   backend contract proof. Frontend implementation waits for A1+A2 approval.
3. **Notifications B — frontend:** authenticated bell, dedicated page, polling,
   pagination/read state, session isolation, accessibility, and real-stack flows.
4. **Notifications C — cumulative readiness:** target-scale/query evidence,
   multi-instance worker proof, dead-letter/replay operational proof, security
   review, and cumulative regression. It adds no deferred triggers by stealth.

## Launch gates and unresolved policy

No implementation-blocking v1 architecture decision remains. Recipient,
trigger, channel, event, worker, API, polling, privacy, and failure semantics are
closed by this package.

Production launch still requires owners to approve Notification, processed
outbox, and dead-letter retention clocks; legal-hold applicability; dead-letter
operator ownership/SLA; monitoring thresholds; the shared cursor secret; and an
equivalent distributed rate-limit strategy when horizontally scaled. No expiry
field or purge worker is implemented before that policy. Email/push, preferences,
grouping, realtime, and follower publication require future ADRs and are not v1
implementation blockers.
