# Community Architecture

- Status: Approved for implementation after policy-neutral retention blocker closure; Beta/Production launch remains gated
- Baseline: `v1.2.0-alpha.1`
- Scope: Community v1 architecture only
- Implementation state: Community A/B/C implemented locally; independent cumulative review pending

## Purpose

Community v1 completes a bounded discussion journey on public Story and Episode
surfaces. Anonymous readers may read eligible discussions. Active authenticated
members may create root Comments, create one-level Replies, edit or delete their
own content, Like useful Comments, and report abuse. Moderators extend the
existing report, reversible hide/restore, and append-only audit workflow to
Comments. Creators participate as members and receive an informational creator
badge; ownership of a Story does not grant moderation authority over another
member's Comment.

The backend remains authoritative for identity, target eligibility, reply
integrity, lifecycle, moderation, privacy, counts, and concurrency. No Community
response or request carries caller-selected actor identity.

All writes use the shared deterministic lock order: authenticated actor advisory
lock, target/thread lock, root/Comment row lock, then dependent rows ordered by
ID. Operations that do not need a level skip it but never reverse the order.
Target lifecycle/moderation paths and Community mutation paths must share the
same target/Comment lock keys. Eligibility is rechecked after waiting and before
commit, preventing torn target, Reply, Like, moderation, or privacy outcomes and
avoiding advisory-lock deadlocks.

## Existing foundation and discrepancy resolution

The design reuses the existing JWT subject and active-account checks,
PostgreSQL transactions, advisory-lock patterns, Problem Details, idempotent
Story Like and Creator Follow patterns, Reader State privacy boundaries, the
`social-mutation` limiter shape, typed moderation reports, reversible direct
moderation state, optimistic concurrency, and append-only moderation audits.

The current `NovelVerse.Application/Features/Comment` files are empty
scaffolds. There is no Comment entity, `DbSet`, configuration, migration,
controller, DTO, test, notification, or outbox. `ModerationTargetType` contains
only Story, Episode, and User. Frontend Comment surfaces are legacy mocks.

The older wireframe decision that specified flat Comments without Replies or
Comment Likes is superseded for Community v1 by this package. The supersession
is explicit in the product decision register; legacy mocks do not define the
backend contract.

## Product boundary

| Capability | Community v1 decision | Reason |
|---|---|---|
| Story Comments | Required | Supports discussion at the work level. |
| Episode Comments | Required | Supports discussion in the reading context for every Story type. |
| Replies | Required, one level only | Provides direct conversation without an unbounded tree. |
| Comment Likes | Required, Like only | Small, understandable usefulness signal using existing toggle patterns. |
| Comment reports | Required | Community cannot ship without abuse reporting. |
| Moderator hide/restore | Required | Reuses the platform moderation authority and audit model. |
| Author edit/delete | Required | Members control current text while audit evidence remains protected. |
| Spoiler marking | Required, whole Comment boolean | Safe reading UX without introducing rich text ranges. |
| Creator badge | Required projection | Gives context without changing authority. |
| Creator moderation | Report only | Story ownership is not platform moderation authority. |
| Notifications | Deferred | MVP explicitly has no notification center; no consumer justifies an outbox table. |
| Review/Rating | Deferred to a separate Community v2 architecture | Different uniqueness, verification, aggregation, privacy, and anti-brigading rules. |
| Multiple reactions | Deferred | Like is sufficient for v1 and avoids enum/product complexity. |
| Mentions, Block, Mute, Feed | Future | None is essential to the initial discussion journey. |
| Real-time delivery | Rejected for v1 | Deterministic HTTP pagination and refresh are sufficient. |
| Rich HTML/Markdown | Rejected for v1 | Plain text materially reduces stored-XSS risk. |

Community v1 is not release-ready until Comments, Likes, reporting,
moderation, privacy cleanup, rate limits, tests, and real-stack browser evidence
all pass together.

## Invariants

1. A Community thread belongs to exactly one real Story or one real Episode.
2. A Comment belongs to one thread and a Reply belongs to a root Comment in the
   same thread.
3. Maximum reply depth is one. A Reply can never receive another Reply.
4. Only an active authenticated account may post, reply, edit, delete, Like,
   Unlike, or report a Comment. Authentication alone is insufficient when the
   account is incomplete, inactive, or deleted.
5. Actor identity is the verified JWT User ID. Request DTOs and routes contain
   no author, liker, reporter, or moderator User ID.
6. Public reads are anonymous but return only lifecycle-eligible targets and
   publicly projectable Comments.
7. Author deletion and account deletion are irreversible tombstones.
   Moderator hide/restore is reversible and remains a distinct state.
8. A moderator-hidden root conceals its entire reply subtree publicly. An
   author/account-deleted root may remain as a neutral tombstone only while it
   has projectable Replies.
9. Comment Like rows are authoritative current state. Counts are derived and
   are never mutable columns on Comment.
10. Plain text is stored and rendered as text. Community v1 never interprets
    Comment content as HTML or Markdown.
11. Public DTOs never expose User IDs, moderation state/reason, report data,
    internal notes, moderator identity, evidence snapshots, idempotency keys,
    or request hashes.

## Target model

Use one `community_threads` table and one `comments` table. A thread has
nullable `story_id` and `episode_id` foreign keys plus a database check that
exactly one is non-null. Partial unique indexes allow at most one thread per
Story and one per Episode. Threads are created lazily in the first successful
post transaction; an empty discussion read does not create data.

This is a strong-FK form of one shared Story-or-Episode target. It avoids a
weak `TargetType + TargetId` pair for primary Community content while keeping
one Comment workflow and query shape. Separate StoryComment and EpisodeComment
tables were rejected because they duplicate replies, Likes, edits, deletion,
moderation, privacy, and API projections. A generic target ID was rejected
because PostgreSQL could not enforce its target existence.

Episode threads reference Episode only; Story ownership and lifecycle are
resolved through Episode's existing required Story relationship. This prevents
duplicated Story identity from drifting.

## Reply model

`ParentCommentId` is null for a root and references a root for a Reply. The
Comment table exposes a unique `(Id, ThreadId)` key, and the composite
`(ParentCommentId, ThreadId)` foreign key references it. PostgreSQL therefore
prevents missing parents and cross-thread/cross-target Replies. A check prevents
self-parenting.

The application loads the parent inside the write transaction and accepts it
only when `ParentCommentId` is null, it is active, moderation-visible, and its
target remains eligible. That check enforces depth one and makes longer cycles
impossible. A Reply-to-Reply attempt, a deleted parent, a hidden parent, or a
parent from another target receives generic 404. Concurrent parent deletion or
hide is protected by row/concurrency checks and returns 409 when the state
changes after validation.

The composite FK alone does not prove that the referenced parent is a root. A
PostgreSQL `BEFORE INSERT OR UPDATE OF parent_comment_id, thread_id` row trigger
must reject a non-null parent whose own `parent_comment_id` is non-null and must
reject any update changing an existing Comment's parent or thread. The trigger is database
defense in depth; the application check remains responsible for lifecycle,
authorization, generic errors, and locking. This closes direct-SQL/import bugs
without moving product policy into a controller.

Root Comments are paged independently. Replies are never embedded as an
unbounded graph; each root exposes an exact projectable `replyCount`, and the
client explicitly loads a cursor-paged Reply list. Replies are ordered oldest
first. A moderator-hidden root and its descendants are omitted. An
author/account-deleted root is emitted as a neutral tombstone only if at least
one active, visible Reply remains. Deleted Replies are omitted because they
cannot have descendants.

## Identity and public authorship

Posting and every Community mutation require an ACTIVE account after legal
acceptance. Pending, inactive, or deleted accounts receive 403. Anonymous and
inactive users may read any discussion whose target is otherwise publicly
eligible.

`User.Status == ACTIVE` is the authoritative existing legal-acceptance gate; a
Community service does not reinterpret legal-document rows independently. An
ACTIVE user whose required `UserProfile` row is missing is an incomplete account
and receives 403 with no mutation. A present but moderation-hidden profile may
participate and is projected through the generic hidden-profile author shape.

Public author projection contains only:

- `displayName` for a visible active profile;
- nullable `creatorSlug` for a safe canonical profile link;
- `isCreator`, calculated by comparing the JWT-independent persisted author to
  the target Story's creator at query time.

It contains no User ID. A hidden profile projects a generic "NovelVerse
member" label, no slug, and no creator badge. An account-unlinked Comment
projects a generic "Deleted member" label. Tombstones expose neither the former
author nor deletion reason. Moderator identity is restricted to moderator
contracts and audits and never appears in Community public DTOs.

No Community table stores IP address, user agent, device fingerprint, raw JWT,
refresh token, email, or social-provider subject.

## Comment content

Community v1 uses normalized plain text plus an `IsSpoiler` boolean covering
the entire Comment or Reply.

- Normalize input to Unicode NFC.
- Normalize CRLF and CR to LF.
- Convert tabs to a single space and trim outer Unicode whitespace.
- Preserve meaningful internal spaces and line breaks.
- Require at least one non-whitespace, non-control Unicode scalar value.
- Allow at most 4,000 Unicode scalar values and at most 40 logical lines.
- Allow ordinary Unicode and emoji.
- Reject unpaired UTF-16 surrogates/ill-formed Unicode before normalization.
- Reject C0/C1 control characters other than normalized LF before storage.
- Reject bidi formatting controls `U+061C`, `U+200E`, `U+200F`,
  `U+202A`-`U+202E`, and `U+2066`-`U+2069`. Permit ZWJ/ZWNJ only inside an
  otherwise meaningful body so valid emoji and scripts remain usable.
- Reject recognized HTML tags, including `script` and `style`; do not sanitize
  and then store HTML.
- Do not parse Markdown or auto-link URLs. URL-looking text remains inert text.
- Reject bodies that become empty after normalization.

The database column is bounded to 4,000 characters; application validation uses
`.NET String.EnumerateRunes()` and frontend guidance uses
an explicit lone-surrogate check followed by
`Array.from(value.normalize("NFC"))` so both count Unicode scalar values rather
than UTF-16 code units. Runtime Unicode-version differences cannot grant
authority because frontend validation is advisory and the server-returned
normalized body is final. The server normalizes before validation, duplicate
comparison, and idempotency hashing; the stored normalized body is the only
authoritative value. Encoded markup such as `&lt;script&gt;` remains literal text.
API and React render the returned body as text.
Spoiler content is not authorization-protected, but the frontend does not add
the body to the rendered accessibility tree until the reader explicitly
reveals it.

## Edit and deletion

### Author edit

An author may edit without a time window while the Comment, parent, and target
are active and moderation-visible. Ownership is checked server-side. Nonowners
receive generic 404. Editing a Reply never changes its parent or thread.

An eligible owner response includes `editedAt`, `updatedAt`, and the
server-issued `editTag`; the integer database version is not exposed.
`EditedAt` is set on the first material body/spoiler change. An identical
normalized update is a successful no-op without a version increment. General
version history is not retained in v1. If a report exists, its immutable
evidence snapshot preserves the reported version even if the current Comment
is later edited.

An eligible author projection carries a server-generated `editTag` formatted as
the strong entity tag `"comment-{commentId}-v{version}"`. Anonymous viewers,
other users, ineligible owners, and tombstones receive `null`. The tag validates
only the author-mutable Comment core, not viewer Like state or derived counts,
and the client must not synthesize it. PATCH sends that exact value in `If-Match`.
Missing/malformed preconditions return 400; a well-formed nonmatching tag returns
409. The database concurrency token remains authoritative; `editTag` is its HTTP
transport rather than a second version. Target/comment locks and a final target
eligibility check occur in the same transaction so a concurrent target Hide or
delete cannot commit a stale edit. Edit uses a dedicated actor-scoped limiter.

### Author delete

Author deletion is always a soft tombstone in v1. It clears `Body`, clears the
spoiler flag, records `DeletedAt` and internal deletion kind, and increments
the concurrency version. It never deletes Reports, report evidence, or audits.
It is irreversible through public or author APIs.

An active root with Replies becomes a neutral tombstone so the Replies retain
context. A root without projectable Replies and every deleted Reply are omitted
publicly. A repeated delete by the same retained author is a safe 204; another
actor receives 404. DELETE requires `If-Match`; a conflicting concurrent edit,
hide, or first delete returns 409.

Empty or later-emptied tombstones remain durable but unprojected in Community
v1; no synchronous or background physical cleanup exists. A repeated DELETE by
the still-linked deleting author returns 204 before stale-tag comparison. If a
Reply, Like, or Report races the first delete, shared Comment locking guarantees
one of two complete outcomes: the mutation commits first and delete then applies
its documented cleanup/evidence behavior, or delete commits first and the later
mutation receives generic 404. No deleted body can be reconstructed.

Moderator hide/restore never sets author-deletion fields. A hidden Comment
cannot be edited or author-deleted through public endpoints. Account-deletion
orchestration may still tombstone it through the internal privacy boundary.
Direct moderator Hide on an author/account-tombstoned Comment returns 409; the report may
still be terminally resolved using its evidence. Restore changes only moderation
visibility and never repopulates a deleted body.

### State precedence

From strongest to weakest public effect:

1. unavailable Story/Episode target: entire discussion returns generic 404;
2. moderator-hidden root: root and subtree are absent;
3. moderator-hidden Reply: that Reply is absent;
4. account/author-deleted root: neutral structural tombstone when needed;
5. account/author-deleted Reply: absent;
6. active Comment: full safe projection.

Restore affects only moderator visibility. It cannot restore an author/account
deleted body.

## Comment Like

Community v1 supports Like only. One `comment_likes` row exists per
`(UserId, CommentId)`. Like and Unlike are authenticated, active-account,
server-confirmed, transactional, and idempotent. Unlike removes the current
row. Self-Like is rejected; Story Like remains a separate contract. A deleted,
hidden, structurally concealed, or target-ineligible Comment returns generic
404 and cannot be Liked.

Counts are exact relational counts derived for only the Comments in the current
page. No `like_count` column, event log, or ranking score is added. Existing
Likes remain stored during temporary moderator/target hiding and become
eligible after restore. All incoming Likes are deleted when a Comment becomes
an irreversible author/account tombstone; the unlink operation also deletes
the departing actor's Likes on other Comments. Tombstones always project
`likeCount = 0` and `isLiked = false`. Actor and Comment locks plus the unique
index close concurrent toggle races. A dedicated Community Like limiter avoids
consuming the existing Story Like/Creator Follow budget.

`isLikedByViewer` reports whether the authenticated viewer currently owns a Like
relationship. `canLike` reports whether that viewer may mutate the Like state now;
it is not a restatement of `!isLikedByViewer`. An ineligible viewer with a retained
relationship therefore receives `isLikedByViewer = true` and `canLike = false`.
The current Unlike endpoint requires the same ACTIVE/profile/target eligibility as
Like, so clients display that state without an enabled Unlike action until the
viewer becomes eligible. Anonymous and tombstone projections never expose viewer
Like state.

## Ordering, pagination, and counts

Root Comments use keyset pagination. Default sort is `OLDEST`; `NEWEST` is the
only alternative. Both order by immutable `CreatedAt` and then `Id` in the same
direction. Replies support only oldest-first `(CreatedAt ASC, Id ASC)`.

The default page size is 20 and the maximum is 50 for roots and Replies.
Cursors are opaque, versioned Base64URL canonical JSON values containing target
or thread identity, nullable parent, sort, page size, timestamp, and ID. They are
strictly decoded and query-bound but deliberately not encrypted or signed: a
cursor confers no authority, and every query independently reapplies target and
lifecycle eligibility. A syntactically valid modified cursor can only choose a
different seek point within the same eligible discussion. Malformed, mismatched,
or unsupported cursors return 400. Cursors do not expire in v1; a version change
returns 400 and the client restarts pagination.
Responses contain `items`,
`nextCursor`, and `hasMore`; v1 returns no total count or page number.

`likeCount` is exact for each active returned Comment. `replyCount` is exact
for active, publicly projectable Replies beneath a returned root. Deleted or
hidden Replies are excluded. Structural root tombstones are not counted as
active Comments. Community v1 exposes no Story-wide or Episode-wide Comment
total.

Keyset pagination prevents offset drift. A mutation never changes ordering
because `CreatedAt` is immutable. The frontend deduplicates by Comment ID,
reconciles edited/deleted rows by version, and offers refresh for content added
on the already-consumed side of a cursor.

## Target lifecycle

Story discussion is publicly readable and writable only when the exact creator
slug and Story slug resolve to the existing public Story-detail eligibility:
PUBLISHED, PUBLIC, not deleted, moderation-visible, and otherwise publicly
projectable.

Episode discussion additionally requires the exact Episode slug under that
Story, PUBLISHED, not deleted, and moderation-visible. PUBLIC Episodes are
ordinary discussion targets. UNLISTED Episodes are direct-only: their exact
reader route may read and, for active users, mutate their discussion, but no
Story listing, feed, count, or adjacent target reveals them.

Draft, archived, deleted, private, or moderator-hidden targets return the same
generic 404 for reads and writes. Owners do not bypass this through public
Community endpoints. Comments remain stored and are not separately owner-
visible. A restored or republished target makes retained Comments visible again
subject to each Comment's own deletion/moderation state. Episode Comments
survive every Story lifecycle transition because their restrictive relationship
remains intact.

Community v1 uses the existing soft-deletion lifecycle. Restrictive Thread FKs
intentionally prevent physical deletion of a Story or Episode while its thread
exists; there is no cascade. Any future hard-target erasure requires a separately
approved FK-safe Community purge/anonymization workflow and cannot be inferred
from the public delete state.

## Moderation integration

Add `COMMENT` to `ModerationTargetType`. Reuse the exact existing categories:
`SPAM`, `COPYRIGHT`, `HARASSMENT`, `HATE`, `SEXUAL_CONTENT`, `VIOLENCE`,
`SELF_HARM`, `MISINFORMATION`, `IMPERSONATION`, `PRIVACY`, and `OTHER`. Reuse
the existing active-duplicate key: one reporter cannot hold a second OPEN or
UNDER_REVIEW report for the same Comment and reason; that duplicate returns 409
and creates no evidence. A different reason remains a distinct report, matching
the current moderation constraint. Reuse the
`OPEN -> UNDER_REVIEW -> DISMISSED | ACTION_TAKEN` workflow,
moderator policy, queue pagination, Problem Details, and generic target
concealment. A member cannot report their own Comment. Report submission and
evidence capture occur in one transaction.

`Comment` receives direct `ModerationVisibility`, `ModerationUpdatedAt`,
`ModeratedByUserId`, and a concurrency version consistent with Story and
Episode. Add `CommentHidden` and `CommentRestored` audit actions. Moderator hide
or restore, optional report resolution, and append-only structured audit rows
commit atomically. An optional client-generated `operationId` is added to the
existing moderation action request. Same-operation/same-payload replay returns
the prior result; reuse with a different payload returns 409. Existing clients
that omit it retain current Story/Episode behavior.

The replay identity is the complete normalized command: moderator actor, target
type and ID, Hide/Restore action, nullable report ID, reason, and trimmed nullable
note. Every field is persisted on the audit row and compared before replay; an
operation ID cannot be reused by a different moderator or with substituted audit
intent.

The first report stores a restricted `CommunityReportEvidence` snapshot of the
reported Comment body, spoiler flag, Comment version, and capture time. It does
not copy author identity, JWT, email, IP, moderator note, or arbitrary JSON.
Evidence is moderator-only and never logged or returned publicly. Later reports
may have their own version-specific snapshot.

Database integrity couples evidence to its report target: moderation reports
expose unique `(id, target_type, target_id)`, evidence has a composite FK
`(report_id, target_type, comment_id) -> moderation_reports(id, target_type, target_id)`, and
`comment_id` also restrictively references Comments. Application validation
and a database check require `target_type == COMMENT`; a second database check
requires exactly 32 bytes of SHA-256 integrity metadata. The service creates the report and exactly one evidence
row atomically. This prevents a valid report and valid Comment from being paired
to different targets, while retaining the existing polymorphic report table.

A hidden root conceals its subtree. Hidden Replies are independently omitted.
Public APIs never reveal the existence, reason, note, reporter, moderator, or
hidden state. Moderators can inspect current content and report-time evidence
through protected moderation DTOs. Creators can report Comments and may edit or
delete only their own Comments; they cannot hide, restore, delete, pin, bulk
manage, or inspect reports for Comments on their Stories.

## Community record classes

Community v1 separates public content, operational state, and restricted safety
evidence. Retention in one class never makes a field eligible for projection in
another class.

### Public Community content

Public Community content is the current Comment body, whole-Comment spoiler
state, safe public author projection, and current Comment Like relationship.
Active eligible content is publicly projectable through the bounded Comment
DTOs. Author deletion removes the body and spoiler state and removes incoming
Likes; account unlink does the same and also removes the public author identity.
A neutral root tombstone may preserve only conversation structure when visible
Replies require it. Deleted bodies, deleted author identity, and deleted Like
relationships are neither retained in public projections nor recoverable through
moderator Restore.

### Operational Community state

Operational state is the minimum non-public data needed to preserve relational
and mutation integrity: Thread and target identifiers, parent relationships,
Comment lifecycle/deletion timestamps, moderation visibility, concurrency
version, nonreversible idempotency hashes, and the nullable restricted
`ModerationReport.ReporterUserId` used for active-report workflow and duplicate
enforcement. It is retained while its owning row is required for integrity,
idempotency, concurrency, workflow, or tombstone structure. Reporter identity is
never public and is nulled immediately by account unlink.
Public DTOs may expose only the already-defined safe lifecycle projection and
server edit tag; they never expose raw lifecycle reasons, moderation identity,
operation IDs, request hashes, or internal versions. Account unlink removes any
nullable actor relationship from this state without waiting for safety-evidence
expiry.

### Restricted safety evidence

Restricted safety evidence consists of the report-time body/spoiler/version
snapshot, report category/status/timestamps, moderation actions and append-only
audits, operation IDs, and the target/integrity metadata required to prove which
record was reviewed. It may remain retained in Community v1 after terminal
resolution, edit, author deletion, or account unlink, but the evidence/audit
payload contains no copied public author or reporter identity. The body snapshot
itself can contain text the author supplied and is therefore sensitive even after
identity unlink.

Only authorized platform moderation and safety operations may access this class,
through protected `private, no-store` projections and audited authorization.
It is excluded from public APIs, creator tools, engagement metrics,
recommendations, discovery, analytics, notifications, and ordinary application
logs. No raw token, cookie, IP address, fingerprint, email, provider subject, or
other unnecessary personal information is stored as Community evidence. These
records are eligible for a future approved expiry policy, but Community v1 does
not assign an expiry date or run an expiry operation.

| Field group | Delete/anonymize rule | Retention and projection rule | Future expiry |
|---|---|---|---|
| Current `Comment.Body` and `IsSpoiler` | Erase on author delete or account unlink. | Public only while active and eligible; a restricted report snapshot is a separate record. | Current content is not kept for expiry once erased. |
| Public author / `AuthorUserId` | Conceal on author tombstone; null the FK on account unlink. | Safe author projection only for an active Comment; never expose the raw FK. | Not retained in safety evidence. |
| `CommentLike` | Delete incoming Likes on a deleted/unlinked author's Comments and all outgoing Likes of an unlinked user. | Public current state/count only; no historical Like record or counter. | Not retained. |
| Thread, parent, lifecycle timestamps, visibility, version | Keep the minimum fields needed for target integrity, concurrency, and neutral tombstones. | Operational; expose only the safe tombstone/capability/edit-tag contract. | Not a safety-expiry candidate. |
| Idempotency hashes | Null the actor link with `AuthorUserId`; hashes contain no raw key/token. | Operational and non-public while the Comment row exists. | Follows any future physical Comment-row policy, not report retention. |
| `ModerationReport.ReporterUserId` | Null immediately on reporter account unlink. | Restricted operational workflow only; never public or copied into evidence. | Identity is already removed rather than deferred. |
| Report snapshot/category/status/timestamps/`ResolvedAt` | Keep after public deletion/unlink without adding public identity. | Moderator/safety-only and `private, no-store`. | Terminal records may be candidates only under future approved policy. |
| Moderation audits, action/operation IDs, integrity metadata | Keep immutable while retained; staff attribution follows the privileged lifecycle. | Moderator/safety-only; excluded from all public and product-derived uses. | Terminal records may be candidates only under future approved policy and no hold. |

## Privacy and account deletion

Add an internal `ICommunityPrivacyService.UnlinkUserAsync` boundary. It accepts
only the orchestrator-supplied server identity and has no production arbitrary-
UserId controller. A development-only current-viewer endpoint may exercise it
in tests, following the existing Social privacy convention.

The operation joins a caller transaction or owns one. The account-deletion
orchestrator must first make the account ineligible for new writes in that
coordinated operation; the service then acquires the same ordered Community actor
locks used by mutations and performs:

1. delete the user's Comment Likes;
2. lock authored Comments in deterministic ID order;
3. delete incoming Likes on those soon-to-be-tombstoned Comments;
4. set `AuthorUserId` null, erase current body, clear spoiler state, mark an
   account-deletion tombstone, set deletion/update timestamps, and increment
   version;
5. preserve incoming Replies from other users;
6. unlink `ModerationReport.ReporterUserId` for reports submitted by that user,
   while retaining report workflow and restricted evidence;
7. preserve append-only moderation audits and restricted safety evidence without
   adding the ordinary user's public identity to either record class.

`AuthorUserId` and report reporter identity therefore become nullable with
restrictive foreign keys. Cleanup runs before a future hard User deletion.
Posting, editing, liking, replying, and privacy cleanup share actor/Comment
locks and revalidate account and target state after waiting, preventing an old
mutation from recreating identifying state. The deletion-ineligible account state
and cleanup must commit before account deletion is considered complete; unrelated
users and their authored Replies remain unchanged.

Moderator and staff accounts are privileged operational identities with a
separate account lifecycle. Disabling one immediately revokes sessions, removes
its public profile and public identity, and prevents further actions. A minimal
disabled User row may remain while restrictive `AssignedModeratorUserId`,
`ModeratedByUserId`, or moderation-audit references preserve restricted safety
attribution; physical deletion is not promised in Community v1. This is an
internal accountability boundary and a separate Production operations policy.
It does not weaken ordinary end-user unlink: ordinary author and reporter links
are nullable and are removed immediately.

Comment rows remain durably related to their soft-deleted target under the
current Story/Episode lifecycle; author/account tombstones remain durable
conversation structure where Replies require them. Open and under-review Comment
Reports, their evidence, and associated audits must remain available until
terminal resolution. Community v1 then retains restricted report evidence and
moderation audits without automatic time-based expiry. No numeric duration,
expiry date, retention clock, legal approval, or purge worker is encoded or
claimed. The former 24-month proposal was rejected during independent review as
an unsupported architecture default and is preserved here only as that historical
finding.

Immediate privacy unlink is independent from later evidence expiry and cannot be
delayed by the absence of a duration. Formal approval of the retention duration
and clock, legal-hold authority and release, audit expiry, purge operation, and
operational owner remains a Beta/Production launch gate. Absence of automatic
expiry is an accepted Community v1 limitation, not a claim that retained records
are permanent.

Community v1 adds no `RetentionUntil`, expiry-date, legal-hold, or policy-version
field to Comment, report, evidence, or audit rows. Existing terminal report status
and `ResolvedAt` provide a future candidate boundary. If policy later requires
per-record holds or classifications, separately managed operational metadata can
reference the stable report/audit identifiers without destructively redesigning
Comment, Report, or Moderation foundations.

A future internal expiry boundary may consider only terminally resolved safety
records under an approved policy version. A separately managed legal hold vetoes
expiry. Any eventual purge must use bounded, cancellable, idempotent, auditable
transactions; delete in FK-safe order; roll back a failed batch without partial
report/audit corruption; and emit only aggregate counts and timestamps without
Comment body or personal identity. Public arbitrary-UserId or arbitrary-record
purge endpoints are prohibited. Community v1 defines this seam but implements no
worker or expiry operation. Append-only means immutable while retained, not an
assertion of immortal storage.

The future production account-deletion orchestrator remains an explicit
dependency: Community exposes the internal transactional unlink boundary and
tests but must not invent a public deletion endpoint. The first Community schema
and unlink implementation do not require a numeric retention policy or purge job;
the unresolved operational policy blocks launch, not implementation.

## Rate limiting and spam controls

All Community write limiters partition exclusively by the already-authenticated
JWT subject, use zero queue, and return the existing 429 Problem Details with
`Retry-After`. No `unknown`, cookie, or IP fallback is permitted for these
authenticated endpoints. Authentication and request-size rejection happen
before a database transaction.

| Policy | Operations | Single provisional token bucket |
|---|---|---:|
| `community-post` | root Comment and Reply create | capacity 5, one token/2 minutes (30/hour sustained) |
| `community-edit` | edit | capacity 10, one token/minute (60/hour sustained) |
| `community-delete` | author delete | capacity 10, one token/minute (60/hour sustained) |
| `community-like` | Like and Unlike | capacity 30, one token/12 seconds (300/hour sustained) |
| `community-report` | Comment report | capacity 5, one token/72 minutes (20/day sustained) |
| existing moderator policy | moderator workflow/hide/restore | retain protected operational policy |

These are provisional single-instance launch defaults, not evidence-derived
product constants. They must be configuration-bound with validated positive
bounds and finalized from focused usability, abuse, and load evidence before
release. Each class uses one token bucket: ASP.NET chained limiters do not make
multiple acquisitions atomic and therefore cannot honestly promise that a
dual-window rejection consumes neither budget. `Retry-After` is the rejected
bucket's replenishment delay rounded up to seconds. Comment and Reply share
`community-post` so alternating routes cannot double the posting budget. Idle
actor partitions must be evictable and instrumented; an implementation whose
partition cache grows indefinitely fails review.

The JSON request body limit is 16 KiB; transport rejection returns 413 before
JSON/content work. Comment validation then enforces the 4,000-scalar limit.
Create/Reply require an `Idempotency-Key` matching
`^[A-Za-z0-9._~-]{1,100}$`; the frontend generates a cryptographically random
UUID and reuses it only for the unchanged pending command. The Comment stores a
SHA-256 key hash and canonical request hash with unique
`(AuthorUserId, CreationIdempotencyKeyHash)`. The request hash binds actor,
operation kind, target/thread, parent, normalized body, and spoiler flag. First
success returns 201. Same-key/same-hash replay returns 200 with the current safe
authoritative projection and `Idempotent-Replay: true`; if the created Comment
is no longer projectable it returns generic 404. Same key with a different hash
returns 409.

The idempotency record lives with the Comment and expires only when that Comment
is physically removed; it adds no independently growing table. Account unlink
nulls the actor link but retains nonreversible hashes. Database uniqueness and
the create transaction make replay safe across API instances. Only root/Reply
creation needs a key: Like/Unlike and repeated author Delete are naturally
idempotent, PATCH uses optimistic concurrency, report duplicate rules already
exist, and moderation actions use operation IDs.

Within the create transaction, an indexed recent-author/thread/parent lookup
rejects an identical canonical body/spoiler pair posted within 30 seconds even
under a new key. Rapid nonidentical posts consume the rate budget. Rejected requests write
no Comment, Like, evidence, audit, or future-event state. No IP fingerprint is
stored. Multi-instance distributed enforcement preserving the same policies and
pluggable non-AI spam signals are future extensions behind the policy/service
boundary.

The CORS contract must allow request headers `Idempotency-Key` and `If-Match`
and expose response headers `Retry-After`, `ETag`, and `Idempotent-Replay` to the
approved frontend origin. Without this additive configuration, browser
preflights and retry UX cannot satisfy the API contract.

## Notification and outbox boundary

Community v1 emits no notifications and creates no outbox table. Reply,
creator-content Comment, Comment Like, and moderation-action notifications are
deferred because there is no notification UI, delivery worker, retention
policy, or retry consumer. Controllers must not send synchronous email/push.
For Beta, members and creators discover discussion changes only by visiting or
refreshing an eligible discussion; this limitation is explicit and no polling is
introduced. Reliable delivery without a consumer would create less trustworthy
UX and operational debt than honest deferral.

Application results should distinguish committed transitions so a future
transactional outbox can be added without changing public DTOs. A future event
requires a unique operation ID, event type, target IDs, minimum recipient ID,
occurred time, and schema version; it must exclude body text, report notes,
moderation reasons, tokens, and public actor data. Unlink/block/privacy rules
must be applied before delivery. This is a documented seam, not a v1 persisted
event contract.

## Review and Rating

Review and Rating do not belong in Community v1. A later Community v2 ADR must
resolve one Review per user per Story, rating-without-text, verified-reader
evidence, update/delete semantics, aggregates and small-cell suppression,
brigading, moderation, lifecycle, and discovery/ranking effects. Reviews will
not be represented as Comments, and no rating/count columns or placeholder API
fields are added now.

## Data model

### CommunityThread

| Field | Rule |
|---|---|
| `Id` | UUID primary key, server generated. |
| `StoryId` | Nullable restrictive FK to Story. |
| `EpisodeId` | Nullable restrictive FK to Episode. |
| `CreatedAt` | UTC `timestamptz`, immutable. |

Check exactly one target FK is non-null. Unique partial indexes enforce one
thread per Story and one per Episode.

### Comment

| Field | Rule |
|---|---|
| `Id` | UUID primary key, server generated. |
| `ThreadId` | Required restrictive FK to CommunityThread. |
| `AuthorUserId` | Nullable restrictive FK to User; null only after privacy unlink. |
| `ParentCommentId` | Nullable composite self-FK with ThreadId; root when null. |
| `Body` | Nullable `varchar(4000)`; required only while active. |
| `IsSpoiler` | Required boolean; false for tombstones. |
| `DeletionKind` | Internal string enum `NONE`, `AUTHOR`, `ACCOUNT`. |
| `CreatedAt`, `UpdatedAt` | UTC `timestamptz`. |
| `EditedAt`, `DeletedAt` | Nullable UTC timestamps. |
| `ModerationVisibility` | `VISIBLE` or `HIDDEN`. |
| `ModerationUpdatedAt`, `ModeratedByUserId` | Nullable moderation metadata. |
| `Version` | Integer optimistic concurrency token. |
| `CreationIdempotencyKeyHash` | Required 32-byte SHA-256 digest of the validated opaque key. |
| `CreationRequestHash` | Required SHA-256 of canonical actor/operation/target/parent/body/spoiler request. |

Checks cover parent-not-self, version/timestamp bounds, active-body/deletion/
author consistency, and tombstone spoiler state. Domain methods own transitions;
the root-parent row trigger protects the cross-row depth invariant.

### CommentLike

UUID primary key, required restrictive `UserId` and `CommentId`, and UTC
`CreatedAt`. Unique `(UserId, CommentId)` is authoritative. Unlike deletes the
row. There is no denormalized count.

### CommunityReportEvidence

UUID primary key, required restrictive `ReportId` and `CommentId`, captured
Comment version, nullable bounded body snapshot, spoiler flag, and UTC
`CapturedAt`. `ReportId` is unique. Its composite report-target FK prevents
evidence/target mismatch. It has no public endpoint.

### Moderation changes

Add `COMMENT` to the application enum, make `ModerationReport.ReporterUserId`
nullable for privacy unlink, add Comment hide/restore audit actions, and extend
moderation projections with moderator-only Comment evidence. Existing Story,
Episode, and User behavior remains unchanged.

## Constraints and indexes

The implementation migration must encode these PostgreSQL constraints (names
follow the repository's explicit snake_case convention):

```sql
CHECK (num_nonnulls(story_id, episode_id) = 1)

CHECK (parent_comment_id IS NULL OR parent_comment_id <> id)
CHECK (version >= 0)
CHECK (updated_at >= created_at)
CHECK (deleted_at IS NULL OR deleted_at >= created_at)
CHECK (
  (deletion_kind = 'None' AND author_user_id IS NOT NULL
    AND body IS NOT NULL AND length(btrim(body)) > 0 AND deleted_at IS NULL)
  OR
  (deletion_kind = 'Author' AND author_user_id IS NOT NULL
    AND body IS NULL AND is_spoiler = FALSE AND deleted_at IS NOT NULL)
  OR
  (deletion_kind = 'Account' AND author_user_id IS NULL
    AND body IS NULL AND is_spoiler = FALSE AND deleted_at IS NOT NULL)
)
```

`comments(id, thread_id)` is the alternate principal key for a restrictive
composite self-FK from `(parent_comment_id, thread_id)`. The migration also
creates a PostgreSQL `BEFORE ROW` trigger equivalent to:

```sql
IF TG_OP = 'UPDATE' AND
   (NEW.thread_id <> OLD.thread_id OR
    NEW.parent_comment_id IS DISTINCT FROM OLD.parent_comment_id) THEN
  RAISE EXCEPTION USING ERRCODE = '23514';
END IF;
IF NEW.parent_comment_id IS NOT NULL AND EXISTS (
  SELECT 1 FROM comments p
  WHERE p.id = NEW.parent_comment_id
    AND p.thread_id = NEW.thread_id
    AND p.parent_comment_id IS NOT NULL
) THEN
  RAISE EXCEPTION USING ERRCODE = '23514';
END IF;
```

The FK separately rejects a missing parent. `community_report_evidence(report_id,
comment_id)` restrictively references the unique moderation-report key
`(id, target_id)` and `comment_id` independently references `comments(id)`.
`CommentLike` references User and Comment restrictively. There is no cascade
path from User, Story, Episode, Thread, Report, or Comment.

NFC, Unicode-scalar/line limits, HTML/bidi policy, target lifecycle, parent
eligibility, `target_type == COMMENT`, and actor authorization require
application/domain enforcement because ordinary row checks cannot inspect those
facts safely. PostgreSQL integration tests must prove both enforcement layers.

Required structural and measured-query indexes are:

- partial unique `community_threads(story_id)` where Story is non-null;
- partial unique `community_threads(episode_id)` where Episode is non-null;
- unique `comments(id, thread_id)` for the composite parent FK;
- unique `comments(author_user_id, creation_idempotency_key_hash)` where author is
  non-null;
- `comments(thread_id, parent_comment_id, created_at, id)` for both root and
  Reply cursor seeks, scanned forward/backward;
- `comments(author_user_id, id)` for privacy cleanup;
- `comments(author_user_id, thread_id, parent_comment_id, created_at)` for the
  bounded duplicate guard;
- unique `comment_likes(user_id, comment_id)`;
- `comment_likes(comment_id)` for page-local exact counts;
- `comment_likes(user_id, id)` for privacy cleanup;
- unique `moderation_reports(id, target_id)` solely as the principal key for
  evidence/target integrity;
- unique `community_report_evidence(report_id)` and an index on `comment_id`.

Use explicit names: `ux_community_threads_story_id`,
`ux_community_threads_episode_id`, `ux_comments_id_thread_id`,
`ux_comments_author_idempotency`, `ix_comments_parent_thread_created_id`,
`ix_comments_visible_roots_thread_created_id`,
`ix_comments_author_id`, `ix_comments_recent_duplicate`,
`ux_comment_likes_user_comment`, `ix_comment_likes_comment`,
`ix_comment_likes_user_id`, `ux_moderation_reports_id_target_id`,
`ux_community_report_evidence_report_id`, and
`ix_community_report_evidence_comment_id`.

All Community-table indexes are created while those new tables are empty. The
new alternate key on existing `moderation_reports` is logically duplicate-safe
because `id` is already the PK, but its non-concurrent lock duration must be
measured against a production-like report table and an explicit deployment lock
budget. If that budget is exceeded, implementation must use a reviewed
concurrent-index/constraint attachment migration strategy rather than silently
accepting a blocking deployment.

No body, public-count, ranking, blanket visibility, or speculative covering
index is approved. Implementation must capture target-scale `EXPLAIN (ANALYZE,
BUFFERS)` before adding any partial/include index beyond this query-shaped set.

## Migration strategy

Delivery authorization refined the migration boundary after architecture
approval. Community A adds one migration after the 13-migration baseline and
creates only `community_threads`, `comments`, their constraints/indexes, and the
root-parent trigger. Comment Like, report evidence, moderation-target, and
privacy-cleanup schema remain a later Community C additive migration. This
split does not weaken the release gate: Community v1 is not release-ready until
those abuse/privacy controls exist. There is no backfill because no real
Community rows exist; frontend mocks are not data. Historical migrations remain
byte-unchanged.

No retention duration, expiry timestamp, or purge-worker state is required in
that migration. Existing report `ResolvedAt` plus stable report/evidence/audit
keys support a future separately approved operational policy without a
destructive migration of the core Comment or moderation relationships. No
migration is created during this architecture-only package.

The Community A migration is generated only during implementation after the
core model is reviewed. A later Community C migration must add Like/evidence/
moderation/privacy constraints as one coherent extension. Neither migration is
independently a release boundary.

## API contract

### Public reads and authenticated creates

- `GET /api/v1/stories/{creatorSlug}/{storySlug}/comments`
- `POST /api/v1/stories/{creatorSlug}/{storySlug}/comments`
- `GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/comments`
- `POST /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/comments`
- `GET /api/v1/comments/{rootCommentId}/replies`
- `POST /api/v1/comments/{rootCommentId}/replies`

GET accepts `sort=OLDEST|NEWEST` for roots, opaque `cursor`, and `pageSize`
default 20/max 50. Reply GET accepts cursor/pageSize and always uses OLDEST.
GET is anonymous with optional viewer JWT. A supplied invalid/expired credential
returns 401 and is never downgraded to anonymous state. The optional viewer is
derived only from authentication; no query, route, or body accepts a viewer ID. POST requires ACTIVE
authentication and `Idempotency-Key`; body is `{ body, isSpoiler }`. First creation returns
201 with the authoritative Comment DTO; replay returns 200 as described above.

### Author mutation and Like

- `PATCH /api/v1/comments/{commentId}` with `{ body, isSpoiler }`
- `DELETE /api/v1/comments/{commentId}`
- `PUT /api/v1/comments/{commentId}/like`
- `DELETE /api/v1/comments/{commentId}/like`

PATCH and author DELETE require
the exact server-issued `editTag` in `If-Match`; clients do not format a tag from
the integer version. Create and PATCH responses expose the matching strong
`ETag`, and collection items expose the same value as `editTag` only to an
eligible owner. The tag covers
the author-mutable Comment core and deliberately excludes derived Like/Reply/
viewer state. PATCH returns 200; DELETE returns 204. Like and Unlike return 200
`{ commentId, isLiked, likeCount, updatedAt }` and are idempotent.

### Reporting and moderation

Use `POST /api/v1/comments/{commentId}/reports` with the existing reason/comment
body. Reuse the moderator queue, detail,
workflow, `POST /api/v1/moderation/actions/hide`, and
`POST /api/v1/moderation/actions/restore`, extended for COMMENT and optional
`operationId`. When omitted the server generates the operation ID, preserving
existing clients; when supplied it enables same-payload replay and changed-
payload 409 behavior.

### Public Comment DTO

The Community A additive DTO contains `id`, nullable `parentCommentId`, nullable
`body`, `isSpoiler`, `isTombstone`, `createdAt`, `updatedAt`, nullable
`editedAt`, nullable `deletedAt`, `isOwnedByViewer`, `canEdit`, `canDelete`,
nullable server-issued `editTag`, safe `author`, and root-only `replyCount`. It
does not expose the raw database version, Comment `AuthorUserId`, or viewer ID.
Anonymous and other-user reads expose false capabilities and a null tag. The
owner flag depends only on the JWT actor and committed author link, never public
author presentation; edit/delete capability additionally reflects current
account/profile, Comment/root, moderation, and target eligibility. Hidden
profiles can therefore remain generically presented while their owner receives
correct capability. Target creators and moderators gain no author capability
from those roles. These fields assist UX and never replace mutation
authorization. Community C adds `likeCount`, `isLikedByViewer`, and `canLike`
without changing the core identity or concurrency contract. Tombstones contain no author, body,
capability, or tag. Hidden rows are not DTOs.

All errors use existing `application/problem+json`:

- 400: validation, cursor/sort, missing/malformed precondition, and self-Like;
- 401: missing/invalid authentication for writes;
- 403: non-ACTIVE account or moderator policy failure;
- 404: unavailable target, Comment, parent, ownership-concealed mutation;
- 409: stale version, changed idempotency payload, duplicate cooldown,
  moderation/lifecycle/concurrency conflict;
- 413: transport/body limit;
- 429: actor budget exhausted with `Retry-After`;
- 500: safe generic unexpected failure.

Every Community read and mutation returns `Cache-Control: no-store` because a
public page may contain viewer-specific state. Moderator responses use
`Cache-Control: private, no-store`. No partial response or mock fallback is
allowed.

## Query and performance strategy

Read stores return DTO projections, never EF graphs. Community A root and Reply
pages each use exactly one SQL command including safe author projection, Like
state/counts, and Reply counts where applicable. No serialization query,
lazy loading, N+1, recursive CTE, full thread rank/count, or unbounded tree is
allowed.

SQL command budgets, measured after HTTP serialization, are:

| Operation | Maximum SQL commands |
|---|---:|
| Root page | 1 |
| Reply page | 1 |
| Create root/thread | 5 |
| Create Reply | 4 |
| Edit/Delete | 3 |
| Like/Unlike | 4 |
| Comment report plus evidence | 5 |
| Moderator hide/restore plus audit | 5 |

The representative PostgreSQL 16 fixture contains 100,000 Comments on one
Story, 1,000,000 Comments globally, 5,000 Replies beneath one root, 1,000,000
Comment Likes, at least 10,000 users, and mixed tombstoned, hidden,
account-unlinked, Story, Episode, PUBLIC, and UNLISTED states.

Warm targets on the local evidence environment are:

- root and Reply page p50 <= 25 ms and p95 <= 100 ms;
- default page measured target <= 128 KiB uncompressed;
- every page hard limit <= 256 KiB uncompressed;
- create/edit/delete/Like p95 <= 150 ms;
- report and moderator action p95 <= 200 ms;
- moderator queue p95 <= 150 ms.

`pageSize` is an item upper bound. After the one bounded projection command, the
server UTF-8-sizes candidates and may return fewer items to remain under 256 KiB;
`nextCursor` is based on the last emitted item so trimmed candidates are fetched
again rather than skipped. This is required because 50 bodies of 4,000
multibyte scalars cannot fit a 256 KiB response. No partial HTTP response is sent.

Use deterministic bulk/COPY seeding into a disposable database, then bounded
cold and warm samples. Record machine/runtime/database settings, SQL, parameter
shape, command counts, response bytes, p50/p95, and `EXPLAIN (ANALYZE, BUFFERS)`
for first/middle/end cursors, maximum/multibyte bodies, heavy Replies,
anonymous/authenticated reads, concurrent mutation contention, moderator queue,
and batched privacy cleanup. Local numbers are evidence for the recorded machine,
not production-SLO claims. Reject full Comment/Like sequential scans, unbounded
sorts, and per-item subqueries that scale with page size. Indexes beyond the
required set need before/after plan evidence.

## Security model

| Severity | Threat | Required control |
|---|---|---|
| Critical | Forged author/moderator or IDOR | JWT-only actor, policy authorization, ownership concealment, no actor DTO fields. |
| Critical | Stored XSS | Normalized plain text, markup rejection, React text rendering, no HTML/Markdown interpreter. |
| High | Bidi/control-character spoofing | Explicit forbidden bidi/control set, scalar-aware normalization, plain-text rendering, tests. |
| High | Cross-target/deep/cyclic Replies | Strong thread FKs, composite parent FK, root-only parent validation, row locks and tests. |
| High | Hidden/deleted target leakage | One lifecycle predicate, subtree concealment, generic 404, no moderation metadata. |
| High | Cross-user cache/session leakage | `no-store`, optional JWT projection in one query, frontend generation/abort guards. |
| High | Spam/flooding and oversized bodies | Transport limit, scalar/line bounds, idempotency, duplicate cooldown, actor limiters. |
| High | Account-deletion races | Shared ordered locks, nullable actor links, transactional cleanup before User deletion. |
| Medium | Duplicate writes and Like races | Idempotency hash, unique keys, advisory/row locks, deterministic 409/replay. |
| Medium | Edit/delete/moderation races | Version preconditions, concurrency tokens, atomic audit/evidence transactions. |
| Medium | Report abuse | ACTIVE actor, self-report rejection, duplicate partial uniqueness, dedicated limiter. |
| Medium | Enumeration | UUID identifiers, target eligibility, generic 404, bounded cursor APIs. |
| Medium | Cursor tampering | Strict query-bound decode and full eligibility recheck; cursor is never authority or a secret. |
| Medium | Open redirect and browser persistence | Canonical internal next paths; no Comment/draft/private payload persistence. |
| Medium | Log leakage | Never log bodies, evidence, report notes, JWTs, identities, or cursors containing secrets. |
| Informational | Multi-node limiter variance | Distributed implementation preserving the approved policy is a deployment gate; no claim of distributed enforcement in v1. |

## Validation plan

### Backend

PostgreSQL/Testcontainers tests cover target FKs/checks, exact target slugs,
PUBLIC and direct-only UNLISTED behavior, anonymous reads, ACTIVE write gates,
invalid-token rejection without anonymous fallback, incomplete-profile denial,
JWT-only identity, root/Reply FK/trigger integrity, depth/cycle/cross-target rejection,
normalization, bidi/scalar parity, and limits, idempotency, edit/delete versions,
tombstones, self-Like rejection, Likes, reports/evidence target coupling,
moderator hide/restore/audit, subtree concealment,
target lifecycle restore, races, privacy unlink, reporter unlink, rate-limit
headers/no-side-effects, real CORS preflight/exposed headers, body-size rejection,
response byte capping without cursor skips, response cache headers, exact
DTO/OpenAPI, command budgets, and regressions outside Community.

Community v1 privacy and safety-record tests must prove immediate public author
removal, authored body/tombstone conversion, outgoing and incoming Like cleanup,
incoming Reply preservation, reporter unlink, restricted evidence preservation,
unrelated-user preservation, cleanup races with Comment/Reply/Like/Report writes,
and absence of restricted evidence from every public, creator, engagement,
discovery, analytics, and notification projection. Schema/OpenAPI tests also prove
that v1 has no expiry duration, expiry job, or public purge contract.

Time-based expiry tests are deferred until formal policy approval. That later
suite must cover the approved clock and duration, terminal versus active reports,
legal hold/release, FK-safe expiry order, idempotent bounded batches,
moderator-reference handling, observability without PII, and account-unlink
interaction. Their deferral does not delay the v1 privacy tests or migration.

Migration tests start PostgreSQL 16 empty, apply all expected 14 migrations,
assert schema/constraints/indexes/model agreement and zero pending migrations.
Performance evidence is opt-in and uses generated disposable data.

### Frontend

Tests cover anonymous read/sign-in, create/reply/edit/delete, draft preservation
on safe failures, server-confirmed Like, report, spoiler reveal, root/Reply load
more, keyset dedupe/reconciliation, tombstones, hidden omission, every Problem
Details status, 401/session switch isolation, stale response cancellation,
Unicode/emoji/plain-text rendering, character/line feedback, focus and live
announcements, mobile/desktop layout, and absence of mock/local persistence.

### Real-stack browser

The full browser scenario uses PostgreSQL, the Release API, Next.js, real JWTs,
and no mocks. It creates Story and Episode fixtures for all Story formats,
posts Story and Episode Comments, makes one-level Replies with two users,
edits/deletes, Likes/unlikes, exercises creator badge/no creator moderation,
reports as a reader, hides/restores as moderator, verifies subtree concealment,
switches users/logs out, posts Unicode and spoiler text, proves the 429 contract,
reloads persistence, and ends with `mockFallbackDetected: false`.

### Clean-database Release proof

Use a disposable PostgreSQL 16 database with no schema. Apply all 14 migrations,
confirm none pending, build and start the actual Release API child process,
poll health repeatedly, execute Community plus existing Reader/Moderation smoke,
verify OpenAPI and no-store headers, and stop/remove only exact disposable
resources. The long-lived development database and healthy development services
remain untouched. No screenshots, traces, tokens, media, raw plans, or dumps
are retained.

## Delivery packages

1. **Community A — backend Comment/Reply foundation:** one core migration,
   domain transitions, strong target/reply constraints, anonymous reads,
   authenticated create/edit/delete, idempotency, limiter policies, OpenAPI,
   PostgreSQL concurrency tests, scale/EXPLAIN, and clean-database proof. It is
   intentionally not release-ready alone.
2. **Community B — frontend Comment/Reply discussion:** typed parser/client,
   shared Discussion UI on Story Detail and all readers, CRUD/Reply/spoiler UX,
   session guards, accessibility, pagination, and removal/isolation of mock
   Comments from real routes. Like/report controls must not pretend to be live
   before Community C.
3. **Community C — abuse, privacy, and social completion:** Comment Likes,
   reports, moderation/evidence, privacy/account unlink, their coherent additive
   migration, cumulative performance/security validation, and corresponding
   frontend integration. Release readiness starts only after this package plus
   final real-stack validation passes.
4. **Community D — independent review and Git closure:** architecture/security
   review, evidence documents, repository hygiene, reviewed commits, PRs, and
   release approval. It adds no product scope.

## Objective product completion map

- **Reader journey complete for Community v1** only when a reader can read an
  eligible Story/Episode discussion, post/reply/edit/delete/Like/report, reload
  persisted truth, and switch sessions without leakage.
- **Community journey complete** only when one-level integrity, pagination,
  spoiler behavior, moderation, privacy cleanup, limits, and scale evidence pass.
- **Creator journey complete** only when creator badges are correct and creators
  can participate/report without receiving hidden moderation powers.
- **Moderator journey complete** only when Comment reports, evidence, workflow,
  hide/restore, subtree concealment, and append-only audits pass.
- **Administrator journey** receives no new v1 feature; the legacy mock admin
  Comment page must not be presented as real moderation.
- **Implementation readiness** requires technically approved architecture,
  finalized privacy-unlink semantics and safety-record classification, and no
  numeric retention duration or purge worker.
- **Beta/Production readiness** requires all packages, real-stack E2E,
  clean-database proof, security review, zero mock fallback, and formal approval
  of retention duration/clock, legal-hold authority/release, audit expiry, purge
  operation and ownership, moderator staffing/SLA, and the applicable distributed
  limiter deployment decision.

No percentage is assigned before these executable gates exist.

## Community C implementation alignment

Community C implements the approved relationship-only Comment Like model, dedicated
Comment report route and restricted snapshot, COMMENT moderation target, audited
Hide/Restore with replayable operation IDs, and transactional privacy unlink. Public
root and Reply reads retain their one-command projection while deriving Like counts
and viewer state. Migration 15 adds the Community C feature schema; additive
migration 16 enforces exact report/COMMENT evidence coupling and 32-byte integrity
hashes while removing the redundant User-only Like index. Neither adds a counter,
reaction, retention-expiry, notification, or creator-moderation structure.

The first cumulative independent review failed on six Medium blockers. Their
closure adds database evidence coupling, incoming-Like cleanup on author deletion,
complete normalized moderation replay binding, ADR-exact limiter defaults,
operation-scoped frontend mutations, and the documented valid
`isLikedByViewer = true`/`canLike = false` state. This history remains explicit;
final approval is not inferred from implementation validation.

The Development privacy verification route remains current-viewer-only. Production
account deletion must make the account ineligible and invoke the internal unlink
service in the same transaction. The in-process rate limiter remains suitable only
for the current single-instance deployment model.

## Self-review and accepted limitations

- Scope is limited to discussion, one-level Replies, Like, moderation, and
  safety; Reviews, feeds, notifications, and rich text are excluded.
- Target integrity uses real FKs rather than a weak polymorphic ID.
- Threading is bounded and never recursively loaded.
- Author deletion, moderator hide, and account unlink are distinct and ordered.
- Counts are derived only for the current page; no permanent counters or ranking.
- No outbox is created without a consumer.
- All high-volume reads have keyset pagination, one-command projections, and
  target-scale evidence gates.
- Viewer state is no-store and session generation guarded.
- Legacy mock Comment routes are explicitly migration debt, not API evidence.
- Community v1 deliberately performs no automatic safety-record expiry. Restricted
  evidence can remain after terminal resolution, while public identity unlink is
  immediate and independently testable.

No binding architecture decision blocks implementation. The numeric retention
duration/clock, legal-hold authority/release, audit expiry, purge operation, and
operational ownership remain deliberately unresolved launch decisions. Account
deletion must call the existing internal unlink boundary when a production
orchestrator is introduced. Community v1 is designed for the current single API
instance; an equivalent distributed rate limiter is mandatory before
multi-instance Community writes. These launch and deployment gates do not permit
weaker implementation or tests.
