# Community C Moderation and Privacy Foundation

## Scope

Community C closes the Community v1 abuse and privacy boundary without adding
Reviews, notifications, feeds, reactions, realtime delivery, creator moderation,
or automatic retention expiry.

## Comment Likes

`comment_likes` stores one restrictive User/Comment relationship with a unique
`(user_id, comment_id)` constraint and a Comment lookup index. The unique index's
leading `user_id` column also serves privacy cleanup, so no redundant User-only
index is retained. Counts
are derived from relationship rows; Comments have no counter column. PUT and
DELETE `/api/v1/comments/{commentId}/like` are actor-locked, idempotent, and return
the exact `commentId`, `likeCount`, `isLikedByViewer`, and `canLike` state. Authors,
inactive actors, tombstones, hidden Comments, and unavailable targets cannot Like.
Author deletion removes all incoming relationships before committing the tombstone.
Like/Unlike and author delete share a per-Comment advisory boundary so a Like that
was waiting at the deletion boundary cannot be recreated or missed by a stale
statement snapshot.

Root and Reply projections calculate `likeCount`, `isLikedByViewer`, and `canLike`
inside their existing single SQL command. Anonymous and tombstone projections
cannot expose viewer Like state. `isLikedByViewer` means an existing relationship;
`canLike` means the current viewer may mutate that relationship now. Consequently,
an inactive viewer can validly receive `true/false`; Unlike remains unavailable
until the actor is eligible again. Like capabilities assist the UI only; the
mutation service repeats every authorization and lifecycle check.

## Reports and restricted evidence

POST `/api/v1/comments/{commentId}/reports` reuses the moderation report workflow
but resolves the target under a row lock and writes a one-to-one restricted
`comment_report_evidence` record atomically. The record contains only the Comment
identifier, normalized report-time body, spoiler state, Comment timestamps,
evidence timestamp, and SHA-256 integrity metadata. Category remains on the parent
report. It does not copy JWTs, cookies, IP addresses, reporter identity, profile
details, or moderator notes.

Evidence is exposed only through moderator-authorized no-store queue/detail
operations. Public Comment DTOs, creator UI, engagement, discovery, and logs do not
contain it. Migration 16 adds a report `(id, target_type, target_id)` alternate key
and a restrictive evidence `(report_id, target_type, comment_id)` foreign key, plus
database checks for COMMENT evidence and exactly 32 integrity-hash bytes. Community
v1 deliberately has no evidence-expiry worker.

## COMMENT moderation target

COMMENT is a first-class moderation target. Hide and Restore use the existing
moderator-only action endpoint, optimistic EF version token, audit table, report
workflow, and unique operation ID. A supplied operation ID may replay the same
normalized command safely. Replay is bound to moderator, target type/ID, action,
nullable report, reason, and the trimmed nullable note; changing any field returns
409 and cannot misrepresent the original audit intent. Creator ownership does not
grant authority.

Hide changes only moderation visibility and therefore conceals a root and its
subtree through the public query contract. Likes remain stored. Restore changes
only moderation visibility, cannot resurrect author/account-deleted bodies, and
does not override an unavailable Story/Episode target. Audit reasons, notes,
moderator identity, evidence, and operation details remain non-public.

## Privacy unlink

The internal `ISocialPrivacyService` now participates in the account-deletion
transaction by both the Social and Community actor advisory locks. It row-locks
authored Comments before deleting relationships or unlinking content, then removes outgoing Comment Likes, incoming
Likes on authored Comments, bodies/spoiler state/public author links on authored
roots and Replies, and reporter links on moderation reports. It preserves neutral
root tombstones when unrelated Replies need structure, unrelated incoming Replies,
restricted evidence, and moderation audits. Cleanup is cancellable, set based,
restrictive-FK safe, and idempotent.

The current Development-only current-viewer route is verification infrastructure,
not a production arbitrary-UserId endpoint. A future production account-deletion
orchestrator must first make/delete the User inside the same transaction and invoke
this internal boundary before committing.

## Rate limits and concurrency

Create, Edit, Delete, Like/Unlike, and report use independent actor-partitioned
token buckets with zero queue. The ADR defaults are respectively capacity/refill
`5/120s`, `10/60s`, `10/60s`, `30/12s`, and `5/4320s`. Rejection is
`429 application/problem+json` with
`Retry-After` when available and no side effect. These in-process limits are
provisional for the current single API instance; multi-instance deployment requires
an equivalent distributed boundary.

All Community actor mutations and privacy cleanup share
`community-actor:{userId}` lock ordering. Like relationships additionally lock
their User/Comment pair and the eligible Comment row. Comment reports lock
the report target before capturing evidence. Comment moderation relies on row locks,
the Comment concurrency token, and operation-ID uniqueness. Privacy cleanup takes
the actor lock before set-based deletion/unlink.

## Independent-review blocker closure

The first cumulative independent review failed on six Medium findings: missing
database evidence/target coupling, retained incoming Likes after author deletion,
under-bound moderation replay, limiter defaults that contradicted the ADR, a global
frontend mutation request ID, and a frontend parser that rejected a valid existing
Like for an ineligible viewer. The additive integrity migration, shared delete/Like
lock, complete replay comparison, corrected options, operation-scoped frontend
requests, and clarified Like semantics close those findings. The failed review is
preserved here; final approval still requires a fresh independent pass.

## Validation evidence

- 35 focused Community tests, including PostgreSQL integration coverage, exercise
  Like idempotency/concurrency, derived viewer projections, evidence, Hide/Restore
  replay, public concealment, privacy, and privacy-unlink racing an incoming Like;
- root and Reply lists remain exactly one reader command after serialization;
- the two Community feature migrations plus the additive blocker correction apply
  from the existing database, produce a 16-migration schema, and the
  model reports no pending changes;
- runtime Release OpenAPI exposes only the approved Community C routes and fields;
- the fresh target-scale fixture used 1,005,000 Comments and 1,000,000 Likes: root
  p95 4.69 ms, Like p95 7.52 ms, Unlike p95 8.95 ms, report p95 8.23 ms,
  moderation queue p95 2.76 ms, Hide/Restore-pair p95 62.58 ms, a 24,670-byte
  response, and 100,000-Like privacy cleanup in 80.37 ms;
- the disposable PostgreSQL 16 Release proof migrated from empty, ran health and
  smoke, and exercised Community CRUD, Like/Unlike, report evidence, Hide/Restore,
  reporter unlink, and evidence preservation;
- cumulative blocker-closure validation passed 223/223 twice, frontend passed
  214/214, and two consecutive real-stack browser workflows passed in 74.9 and
  73.2 seconds with
  `mockFallbackDetected: false`.

Before those two successful browser runs, two closure-validation attempts failed
because the E2E harness still used the superseded pre-ADR Like/report quota
thresholds. The harness was corrected to exercise the approved capacity-30 Like
bucket and capacity-5 report bucket; the failures were not hidden or reclassified.

## Final evidence-gate closure

The subsequent focused approval review found no remaining product or security
defect, but did not approve Community v1 because two executable-evidence gates were
still incomplete: privacy unlink had no deterministic race proof against moderator
Hide/Restore, and the browser summary did not expose stable concurrency/limiter
booleans. That failed approval decision remains part of the review history.

The database race harness now labels the real EF/Npgsql connections and uses an
external `SELECT ... FOR UPDATE` barrier plus an observed
`pg_stat_activity.wait_event_type = 'Lock'` state. It proves which operation reached
the shared Comment-row boundary first without timing luck or retry loops. Privacy
keeps its production order: social actor advisory lock, Community actor advisory
lock, ordered profile locks, ordered authored-Comment row locks, then set-based Like,
body/identity/spoiler, and reporter cleanup. Hide/Restore remains a versioned
moderation transaction; the test does not replace either service with a mock.

All four forced orderings pass:

- unlink first makes the already-loaded Hide or Restore fail safely on optimistic
  concurrency; no moderation audit or report transition from the failed command is
  persisted;
- Hide first commits its unique Comment/report audits and visibility before unlink
  removes body, spoiler, author, reporter, and Likes;
- Restore first commits visible moderation truth before unlink produces the neutral
  account-deletion projection;
- unlink first against Restore leaves the prior hidden state and prior audit intact.

Each ordering directly verifies Comment/body/spoiler/author/version/visibility,
reporter nulling, zero target Likes, unchanged evidence hash and body snapshot,
unique operation audit, preserved incoming Reply, privacy-unlinked authored Reply,
already-deleted equivalence, an unrelated User/Comment/Like, and the public API
projection. The fresh Release evidence passed 2/2 focused race tests (covering four
barriers) and 35/35 complete Community tests with zero skips. No production query,
lock, API, or migration changed, so the existing full-scale evidence remains the
applicable performance result.

The first deterministic assertion run expected an already author-deleted Comment to
retain its author-delete marker. The observed account-deletion marker was the correct
privacy result because unlink upgrades every still-linked authored row to the stronger
account-deletion state; only the test expectation changed. A separate first Release
test invocation failed before test setup because the execution sandbox denied Docker
named-pipe/config access. Docker health was verified outside that sandbox boundary and
the complete affected Release race run then passed 2/2. That event was classified as
an infrastructure-access failure, not as a product-test retry or a passing assertion.

## Retention and launch gates

Community C does not change the policy-neutral retention model. There is no numeric
retention promise, automatic purge, legal-hold operation, or AI moderation claim.
Final independent Community validation remains required before release approval.
