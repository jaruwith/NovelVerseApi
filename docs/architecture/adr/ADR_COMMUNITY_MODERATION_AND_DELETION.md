# ADR: Community Moderation and Deletion

- Status: Accepted after policy-neutral retention blocker closure; Beta/Production launch remains gated
- Baseline: `v1.2.0-alpha.1`
- Scope: Community v1

## Context

Community content has three different removal causes: an author can delete their
own content, a moderator can hide policy-violating content, and account deletion
must unlink private identity. Treating these as one flag would make restoration,
audit, privacy, and public projection ambiguous.

NovelVerse already has authenticated reporting, moderator hide/restore,
optimistic concurrency, and append-only audit foundations for Story and Episode.
Community must extend those foundations without giving content owners hidden
moderator powers.

## Decision

Keep author deletion, account-deletion unlink, and moderator visibility as
separate state dimensions.

### Author edit

An active authenticated author may edit an active, visible Comment without a time
window while its target and parent remain eligible. `If-Match` carries the
Comment version. A stale version returns `409`; a missing or malformed precondition
returns `400`. The server normalizes and validates the body again. A material
change sets `EditedAt`, `UpdatedAt`, and increments `Version`; an identical
normalized request is a no-op. Community v1 stores no public or private edit
history.

### Author delete

Author delete is an irreversible soft delete. It clears the body and spoiler flag,
sets `DeletionKind = AUTHOR`, records `DeletedAt`, and increments `Version`.
It deletes incoming Comment Likes; a tombstone exposes zero Like state/count.
Repeated delete by the same author returns `204`. A deleted root is a neutral
tombstone only when visible Replies require context; a deleted Reply and an empty
deleted root are omitted. Authors cannot restore deleted content.
Unprojected tombstone rows are never physically removed in v1. Shared Comment
locking makes Reply/Like/Report versus delete resolve as one complete ordering;
no deleted body is restored from a retry.

### Moderator hide and restore

Add `COMMENT` to the existing moderation target model. A moderator Hide changes
only moderation visibility; Restore reverses that dimension. Every action is
authorized, concurrency checked, performed atomically with an append-only audit,
and may use an optional operation ID for idempotent replay. Public DTOs never
include the report reason, internal note, moderator identity, or lifecycle reason.

A hidden root conceals its Replies. A hidden Reply alone is omitted. The author
gets no public bypass and cannot edit, delete, Like, or Reply while the Comment is
hidden. Restore cannot resurrect an author- or account-deleted body.
Direct Hide on an already author/account-tombstoned Comment returns `409`; its report can
still be resolved from retained evidence.

### Report evidence

Reports use the existing category and workflow model and reject self-reporting.
Duplicate-report behavior remains the existing user/target policy. A moderator-
only `CommunityReportEvidence` snapshot stores the reported Comment version,
body, spoiler flag, and capture time so later edit or privacy unlink does not
rewrite the safety record. It stores no email, JWT, IP, internal note, or public
moderator identity. Composite `(ReportId, CommentId)` integrity binds the
evidence to the report's actual target as well as to the Comment FK.

Community records have three explicit classes:

- **Public content:** current body, spoiler state, safe author projection, and
  current Like relationships. Delete/unlink erases or tombstones these fields.
- **Operational state:** lifecycle timestamps, parent/target integrity,
  moderation visibility, concurrency version, and nonreversible idempotency
  hashes, plus nullable restricted reporter identity while required for active
  workflow and duplicate enforcement. It is non-public and retained only while
  its row is needed for safe operation or conversation structure; account unlink
  nulls reporter identity immediately.
- **Restricted safety evidence:** report-time snapshot, category/status/timestamps,
  actions/audits, operation IDs, and required integrity metadata. It is accessible
  only to authorized platform moderation/safety operations with
  `private, no-store` handling and never enters public/creator tools, engagement metrics,
  recommendations, discovery, analytics, notifications, or ordinary logs.

Restricted evidence and audit payloads store no raw token, cookie, IP,
fingerprint, email, provider subject, copied author/reporter identity, or
unnecessary personal information. The supplied body snapshot remains sensitive
and moderator-only after unlink.

### State precedence

Public projection applies this order:

1. unavailable Story or Episode: generic target `404`;
2. moderator-hidden root: conceal root and subtree;
3. moderator-hidden Reply: omit Reply;
4. author/account-deleted root: neutral tombstone only when needed;
5. author/account-deleted Reply: omit;
6. active visible Comment: normal projection.

### Creator authority

Creators may comment, Like, edit/delete their own content, and report. Owning the
Story does not permit hiding, deleting, pinning, bulk-managing, viewing reports,
or restoring another member's Comment. Platform moderators alone use moderation
actions.

## Privacy unlink

An internal `ICommunityPrivacyService` participates in the future production
account-deletion orchestrator and shared actor locking. It has no public arbitrary-
user endpoint. In one coordinated cleanup it:

- deletes the user's Comment Likes and incoming Likes on their authored Comments;
- nulls `AuthorUserId`, clears body/spoiler, and marks authored Comments and
  Replies as account-deleted tombstones;
- preserves incoming Replies under neutral root context;
- unlinks nullable report-reporter identity while retaining the report and its
  evidence;
- retains restricted moderation audit attribution under the privileged staff
  lifecycle, without retaining the ordinary user's public identity.

The orchestrator first makes the account ineligible for new writes. The cleanup
then deletes outgoing Likes and incoming Likes on authored Comments, erases
authored bodies/spoiler state, nulls public author and reporter relationships,
preserves incoming Replies under neutral tombstones, increments Comment versions,
and leaves unrelated users unchanged. Account ineligibility and cleanup commit
before deletion is complete; shared ordered locks and eligibility rechecks prevent
an old mutation from recreating a relationship afterward. Restrictive nullable
User FKs remain coherent, and unlink never waits for a future expiry policy.

Moderator and staff accounts use a separate privileged operational lifecycle. A
disabled staff account immediately loses sessions, public profile, public
identity, and action authority. A minimal disabled User row may remain while
assigned-report, Comment-moderation, or audit FKs preserve restricted safety
attribution. Physical staff-row deletion is not promised by Community v1 and is
a separate Production operations policy; ordinary end-user unlink remains
immediate and is not weakened by this exception.

Races with posting, editing, deleting, Liking, and reporting serialize through
the existing actor/advisory-lock boundary. A future production account-deletion
orchestrator must call this internal boundary.

Open and under-review Community Reports, evidence, and associated audits remain
available through terminal resolution. Community v1 also retains those restricted
records after terminal resolution without automatic time-based expiry. It encodes
no duration, expiry date, purge worker, or claim of legal approval. The former
24-month proposal was rejected during independent review as an unsupported
default; this historical finding is intentionally preserved.

Existing terminal report status and `ResolvedAt` are sufficient for the first
Community migration. It adds no `RetentionUntil`, legal-hold, or policy-version
field. A future approved policy can attach separately managed hold/classification
metadata to stable report/audit identifiers without destructively redesigning
Comment, Report, or Moderation relationships.

The future internal expiry boundary may select only terminally resolved records
under an approved policy version, and a separately managed legal hold vetoes
expiry. An eventual purge must be privileged, bounded, cancellable, idempotent,
auditable, transactional and FK-safe; a failed batch rolls back without partial
report/audit corruption. Metrics and logs contain only aggregate counts and
timestamps, never body text or personal identity. No public arbitrary-UserId or
arbitrary-record purge endpoint is permitted. Community v1 implements no worker
or expiry operation; append-only records remain immutable while retained.

Formal approval of the retention duration and clock, legal-hold authority and
release, audit expiry, purge operation, and operational ownership remains a
Beta/Production launch gate. This policy-neutral model closes the implementation
blocker while honestly accepting the absence of automatic expiry in v1.

## Consequences

- Restoration remains honest: it reverses moderation, never author intent or
  privacy erasure.
- Replies can retain understandable context without exposing removed identity.
- Safety evidence survives later edits and unlink while public data is minimized.
- Direct count and state projections must exclude hidden/deleted rows consistently.
- Account deletion needs a coordinated internal transaction rather than cascade
  deletion through user FKs.

## Validation obligations

Executable tests must cover ownership concealment, optimistic edit/delete races,
idempotent delete, edit versus Hide, delete versus report, Hide/Restore audit,
hidden-root subtree concealment, tombstone projection, self-report rejection,
report evidence privacy, creator non-authority, privacy unlink, incoming Replies,
outgoing/incoming Like cleanup, reporter anonymization, restricted evidence and
unrelated-user preservation, concurrent unlink/mutations, and absence of internal
moderation fields or evidence in public OpenAPI and serialization. Schema tests
must prove no v1 expiry duration, expiry job, or public purge contract and include
clean-database/migration-from-zero coverage. Time-based expiry and legal-hold
release tests remain deferred until policy approval.
