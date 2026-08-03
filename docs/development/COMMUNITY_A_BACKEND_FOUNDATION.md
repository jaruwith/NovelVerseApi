# Community A Backend Comment and Reply Foundation

- Status: implementation complete; final validation evidence is recorded below
- Branch baseline: `feature/community-architecture` at `13d46ba500bb7f4ee97e5fc101827f82af880505`
- Release baseline: `v1.2.0-alpha.1`
- Migration: `20260802164602_AddCommunityCommentReplyFoundation`

## Scope and architecture alignment

Community A implements the approved Story/Episode Comment and one-level Reply
foundation only. It deliberately does not implement Comment Likes, Comment
reports/moderation actions, privacy unlink execution, Reviews/Ratings,
Notifications/Outbox, feeds, mentions, blocks/mutes, ranking, rich HTML, or
realtime delivery.

Delivery authorization refined one architecture packaging detail: the approved
architecture initially described one combined Community migration. Community A
was explicitly limited to `CommunityThread` and `Comment`; the coherent
Like/report/evidence/privacy schema extension remains Community C. This is not a
release-boundary claim and Community v1 remains blocked from release until the
abuse and privacy package exists.

## Schema and integrity

`community_threads` has restrictive nullable Story/Episode foreign keys,
`CHECK (num_nonnulls(story_id, episode_id) = 1)`, and partial unique indexes for
one thread per target. `comments` uses one table for roots and Replies, a
restrictive Thread FK, nullable restrictive Author FK for future account unlink,
`(Id, ThreadId)` alternate key, and composite parent FK.

The migration creates `trg_comments_one_level_reply` and
`enforce_comment_one_level_reply()`. The `BEFORE INSERT OR UPDATE` trigger rejects
cross-thread parents, Reply-to-Reply depth, self-parenting, and later Thread or
parent transitions. Check constraints enforce active/tombstone body-author
consistency, SHA-256 hash lengths, timestamp ordering, and nonnegative versions.
No cascade, count, ranking, retention, legal-hold, notification, Like, or report
column/table was added.

## Text policy

`CommentTextNormalizer` is server-authoritative. It normalizes CRLF/CR to LF,
tabs to spaces, applies NFC, trims outer whitespace, and then enforces 4,000
Unicode scalars and 40 lines using .NET Rune enumeration. It rejects empty or
format-only bodies, ill-formed UTF-16/lone surrogates, recognized HTML tags and
comments, bidi controls, C0/C1 controls except LF, and format controls other than
ZWJ/ZWNJ. Thai, combining text, emoji, astral characters, newlines, and encoded
markup rendered as literal text remain supported. Markdown and link rendering
are not server features.

## Eligibility and target resolution

Story targets require exact creator/Story slugs, PUBLISHED, PUBLIC, not deleted,
and moderation VISIBLE. Episode targets additionally require exact owning Story
and Episode slug, PUBLISHED, not deleted, moderation VISIBLE, and PUBLIC or
direct-route UNLISTED visibility. Draft, archived, deleted, hidden, private,
cross-creator, and cross-Story targets are generically concealed. Mutations lock
and recheck the target; stored discussions remain concealed if a target later
becomes unavailable.

Writes require a JWT-derived actor, ACTIVE status, and an existing profile. No
request DTO accepts `UserId`. Hidden profiles project a generic public author;
the informational creator badge is server-derived.

## API contract

Implemented additive routes:

- `GET|POST /api/v1/stories/{creatorSlug}/{storySlug}/comments`
- `GET|POST /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/comments`
- `GET|POST /api/v1/comments/{commentId}/replies`
- `PATCH|DELETE /api/v1/comments/{commentId}`

GET is anonymous with optional JWT-derived viewer context, while a supplied
invalid credential returns 401 rather than falling back to anonymous. No read
accepts a caller-supplied viewer ID. Mutations require authentication. All Community
responses, including failures, receive `Cache-Control: no-store`. OpenAPI
documents anonymous reads, secured writes, 200/201/204 and Problem Details
400/401/403/404/409/413/429/500 responses. Public DTOs exclude raw actor IDs,
database versions, idempotency hashes, moderation internals, and future fields.

## Creation and idempotency

Root and Reply POST require a 1-100 character URL-safe `Idempotency-Key`.
Persistence stores only SHA-256 key and normalized request hashes. The request
hash binds actor, operation, target or parent, normalized body, and spoiler
state. The actor lock, target/root lock, lazy thread upsert, and Comment insert
are one transaction. First creation returns 201; same-payload replay returns the
current safe representation with 200 and `Idempotent-Replay: true`; changed
payload reuse returns 409. A bounded 30-second identical-body guard prevents
rapid duplicate rows under a new key.

Replies resolve the exact root and Thread, recheck target lifecycle, require an
active visible root, and are protected by both the composite FK and root-only
trigger. A Reply cannot target another Reply or another Thread.

## Edit, delete, and tombstones

Create and PATCH representations expose a strong
`"comment-{commentId}-v{version}"` editTag to their eligible acting owner. List
and Reply-list projections expose that tag only when the authenticated viewer
has an approved author mutation capability; anonymous and other-user reads see
`null`. The raw integer is not public. PATCH
and DELETE require the exact tag in `If-Match`. Missing/malformed tags return
400, stale tags return 409, and ownership failures are generically concealed.
Normalized no-op PATCH leaves version and `EditedAt` unchanged; material edit
increments the database version and sets the first edit timestamp.

Author delete is irreversible. It clears body/spoiler and increments version.
A deleted Reply is omitted. A deleted root is a neutral authorless/bodyless
tombstone only while visible Replies need context; empty deleted roots remain
stored but unprojected. A repeated delete by the still-linked author returns 204
before stale-tag comparison. No restore or moderator endpoint is part of A.

## Viewer capability contract closure

The initial Community A projection exposed author presentation and `editTag` but
did not carry the optional viewer into root/Reply reads. That was insufficient
for Community B: hidden profiles deliberately collapse to the generic
`NovelVerse member` author, and display names, creator slugs, badges, or roles
cannot prove Comment ownership.

Every public Comment projection now contains `isOwnedByViewer`, `canEdit`, and
`canDelete`. Anonymous viewers receive three false values and no `editTag`.
For an authenticated viewer, ownership is derived only from the JWT actor and
the committed `AuthorUserId`; no user ID is exposed. `canEdit` and `canDelete`
add the same current account/profile, Comment visibility/lifecycle, and target
eligibility enforced by author mutations. Reply edit additionally requires its
root to remain active; author delete remains available for an otherwise eligible
visible Reply beneath an author-deleted root, matching the existing delete
transaction. Hidden profile presentation does not erase ownership. Target
creator or moderator status alone grants no author capability. Tombstones have
all capabilities false and no tag.

These fields are UI assistance only. PATCH and DELETE continue to derive the
actor from authentication and independently enforce ownership and lifecycle.

## Pagination and response bounds

Roots support OLDEST (default) and NEWEST; Replies are OLDEST. Versioned
canonical Base64URL cursors bind the target or root, sort, page size,
`CreatedAt`, and `Id`. They are deliberately unsigned but opaque/strictly
validated; malformed, noncanonical, tampered, wrong-target, wrong-parent,
wrong-sort, or wrong-page-size cursors return 400. Default page size is 20 and
maximum is 50. There are no totals, page numbers, ranking, or recursive trees.

The projection fetches one look-ahead row, performs linear per-item byte
accounting, and verifies the final serialized envelope remains at or below
256 KiB. If necessary it emits fewer items with a continuation cursor.

## Rate limits and CORS

Three configurable provisional single token-bucket policies cover shared
root/Reply creation, edit, and delete. Partitions use only authenticated JWT
subjects, have zero queue, use the framework's idle partition eviction and
instrumentation, and do not rate-limit invalid credentials ahead of the 401
challenge. Rejection is side-effect-free 429 Problem Details with `Retry-After`.
Local frontend CORS permits `Idempotency-Key` and `If-Match` and exposes
`Retry-After`, `ETag`, and `Idempotent-Replay`. A distributed limiter remains a
multi-instance deployment gate.

## SQL budgets and concurrency

Command interception counts commands after serialization. Root list and Reply
list each execute exactly one parameterized projection command. Root creation
is at most five commands; Reply creation at most four; edit and delete at most
three. There is no lazy loading, graph Include, recursive query, N+1, fallback
query, or serialization-triggered query.

Viewer capability derivation is part of those same list projections: it adds no
per-row lookup, graph load, cache, or serialization query.

Executable PostgreSQL tests cover concurrent first-thread/same-key creation,
changed-payload conflict, concurrent edits with one winner, Reply versus root
delete, target hide versus create, trigger enforcement, cross-thread parent,
lifecycle concealment, idempotent repeated delete, and retry-visible committed
truth. Target/root row locks plus actor advisory ordering yield one committed
state; no application advisory lock is used for anonymous reads.

## Index and target-scale evidence

Constraint/query-backed indexes are limited to:

- unique Story and Episode thread targets;
- `(ParentCommentId, ThreadId, CreatedAt, Id)` Reply cursor seeks and composite-FK support;
- filtered `(ThreadId, CreatedAt, Id)` visible-root seeks, added only after the
  million-row plan showed a 100,000-row bitmap heap scan and bounded sort;
- `(AuthorUserId, Id)` future unlink lookup;
- unique `(AuthorUserId, IdempotencyKeyHash)` replay lookup;
- bounded recent-duplicate lookup;
- EF-required parent composite-FK support.

The first million-row measurement failed honestly at roughly 138 ms warm p95.
Full EXPLAIN showed PostgreSQL joining and sorting all 100,000 target roots before
the limit. Moving the bounded ordered root seek ahead of author/profile
projection improved the shape, and the strengthened 10,002-actor fixture then
revealed a separate 100,000-row bitmap heap scan through the generic Thread FK
index. The measured filtered root index removed that scan and bounded sort.

The final disposable PostgreSQL 16 fixture contains 1,005,000 Comments globally,
100,000 roots on one Story, 5,000 Replies beneath one root, 10,002 actors, and
mixed active/deleted/hidden Comment states, unavailable unrelated targets, and
maximum/multibyte bodies. Final warm p95 measurements in milliseconds were:
root page 4.12, first/middle/late/newest pages 4.04/2.77/2.98/7.21, Replies 4.95,
root create 61.05, Reply create 13.28, edit 27.11, delete 14.33, and tombstone
projection 3.23. The cold first root read was 2.84 ms; the maximum page response
was 21,809 bytes. Full-projection EXPLAIN executed in 1.19 ms, used
`ix_comments_visible_roots_thread_created_id`, and showed no Comments sequential
scan. At this fixture, the visible-root index occupied 101,089,280 bytes and the
Reply/composite-FK index 117,030,912 bytes; measured write latencies include both
index maintenance costs. These are local engineering measurements, not a
production SLO.

The viewer-capability closure changed scalar projection and optional-viewer
parameters, not the bounded root seek, joins, fixture cardinalities, or index
definitions. A fresh disposable PostgreSQL 16 regression with 5,000 roots kept
root and Reply reads at exactly one command, used
`ix_comments_visible_roots_thread_created_id`, executed EXPLAIN in 0.23 ms, and
measured 2.85 ms warm p95 across 20 reads. PostgreSQL also selected a bounded
Comments sequential subplan at this small cardinality; the root seek remained
indexed. The unchanged million-row fixture was intentionally not reseeded: its
previous full-projection 1.19 ms EXPLAIN/no-Comments-sequential-scan and latency
evidence is reused for the unchanged scale shape, while the new viewer-aware
projection evidence is fresh.

## Validation and security

Focused tests cover text normalization/safety, target lifecycle, root/Reply
CRUD, idempotency, edit tags, tombstones, cursor isolation, one-command reads,
write budgets, concurrency, HTTP no-store, invalid credentials, and runtime
OpenAPI. The clean-database Release proof applies all 14 migrations from zero,
starts the real Release API, performs five health checks, exercises Community
Story/Episode roots, Reply, edit conflict, delete/tombstone, Unicode, limiter,
OpenAPI, and the existing Reader/Moderation smoke, then removes exact disposable
resources.

Concrete controls address IDOR, forged authors, cross-target Replies, stored
XSS/unsafe Unicode, oversized requests, cursor mismatch, idempotency poisoning,
target lifecycle leakage, deleted-body/author leakage, race outcomes, invalid
credential downgrade, and unbounded reads. No token, IP, cookie, fingerprint,
raw idempotency key, or unnecessary PII is stored by Community A.

## Accepted limitations and remaining work

- Community B must implement the typed frontend Comment/Reply discussion UI;
  the current frontend remains unchanged.
- Community C must implement Likes, reports, moderation Hide/Restore/evidence,
  the approved privacy unlink/account-deletion transaction and race proof, and
  their cumulative UI/E2E/security evidence.
- Moderator visibility fields exist only as lifecycle preparation; Community A
  exposes no moderator action and changes no moderation target enum.
- Empty tombstones are physically retained but unprojected in v1.
- Cursors do not expire and are unsigned; every embedded query binding is still
  strictly validated.
- Automatic evidence expiry, retention duration, legal hold, and purge workers
  remain outside Community v1 implementation and are Production/Beta gates.
- In-process provisional limiters require a reviewed shared-store equivalent
  before multi-instance deployment.

Viewer-capability closure validation: focused Community tests 25/25 PASS with
zero skips, including the fresh bounded projection regression; the unchanged
million-row fixture was deliberately excluded as described above. The
clean-database Release proof passed in each of two consecutive complete
non-scale backend runs with all 14 migrations and runtime capability parsing.
Both runs passed 213/213 with zero skips. Release restore/build passed with zero
warnings/errors, and the direct/transitive NuGet vulnerability scan found zero
vulnerable packages. Exact final repository hygiene is recorded by the task
completion report. Community B may resume after this validated contract closure.
