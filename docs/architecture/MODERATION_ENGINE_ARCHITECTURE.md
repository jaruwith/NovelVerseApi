# Moderation Engine Architecture

## Scope and principles

Epic 11 adds human, role-protected moderation for `STORY`, `EPISODE`, and
`USER`. An Episode report covers its current NOVEL, COMIC, or VIDEO
representation. Comments, messages, reviews, collections, blocks, comic pages,
individual images, and providers are not separate targets. The system records
reports; it never infers that a report is valid.

Moderation is reversible and distinct from publication, author archive, soft
delete, and account authentication. Public concealment is effective after the
moderation transaction commits and on the next request. There is no runtime
response cache, Redis, CDN cache, or fallback DTO to invalidate in Epic 11.

## Selected model

### Reports and targets

`ModerationReport` uses a stable `TargetType` plus `TargetId`. This is preferable
to three nullable foreign keys or three report tables because workflow, queue,
duplicates, and future target kinds remain one contract. PostgreSQL cannot
express a polymorphic foreign key, so the application validates the typed target
inside the report transaction. Reporter and assigned-moderator IDs retain
restrictive user foreign keys. Target identity is deliberately retained if the
content later becomes unavailable.

The same reporter cannot have another `OPEN` or `UNDER_REVIEW` report for the
same target and reason. Service validation provides the normal conflict, and a
partial unique PostgreSQL index closes the concurrent race. A database unique
violation maps to HTTP 409. Resolved rows do not block a later report.

Reasons are `SPAM`, `COPYRIGHT`, `HARASSMENT`, `HATE`, `SEXUAL_CONTENT`,
`VIOLENCE`, `SELF_HARM`, `MISINFORMATION`, `IMPERSONATION`, `PRIVACY`, and
`OTHER`. Comments are optional trimmed plain text, at most 1,000 characters.

### Target state

Story and Episode receive `ModerationState` (`VISIBLE`/`HIDDEN`),
`ModerationUpdatedAt`, `ModeratedByUserId`, and a concurrency version. The user
public-profile state lives on `UserProfile`; hiding it does not suspend login
and does not cascade to authored Stories. Each Story remains independently
moderated.

Direct fields preserve referential integrity and keep high-frequency public
queries simple. A generic state table would reintroduce polymorphic validation
and joins to every public query. Reusing archive/delete is rejected because it
loses moderation intent and safe restoration.

### Public visibility policy

One application-owned policy is expressed consistently by public queries:

- Story discovery/detail requires existing publication/visibility/deletion
  rules, visible Story moderation, and at least one qualifying visible Episode
  for discovery.
- Episode list/detail/content requires an accessible Story and visible Episode.
- Hidden Episodes do not contribute to latest-Episode metadata or count.
- Hidden Story and Episode public requests return ordinary 404 Problem Details.
- User-profile concealment affects the profile only; authored Stories remain
  governed by their own state.

Owners do not bypass concealment through public endpoints. Moderators inspect
targets and history through authenticated moderation contracts.

Episode hide/restore touches `Story.updated_at` in the same transaction.
Story hide/restore touches its own timestamp. Report submission, assignment,
workflow-only changes, and audit reads do not.

Bookmarks and progress are retained. Library items add `isAvailable` and a
generic `unavailableReason`; unavailable Stories have no reader action.
Continue Reading omits hidden Stories/Episodes deterministically rather than
creating broken links. Moderation details are never exposed.

## Workflow and actions

Report states are:

- `OPEN -> UNDER_REVIEW | DISMISSED | ACTION_TAKEN`
- `UNDER_REVIEW -> DISMISSED | ACTION_TAKEN`
- `DISMISSED` and `ACTION_TAKEN` are terminal in Epic 11.

Starting review assigns the acting moderator and sets review timestamps.
Content action and `ACTION_TAKEN` resolution may occur atomically. Repeated
resolution, hide, or restore conflicts with HTTP 409.

Actions are `HIDE_STORY`, `RESTORE_STORY`, `HIDE_EPISODE`, `RESTORE_EPISODE`,
`HIDE_USER_PUBLIC_PROFILE`, and `RESTORE_USER_PUBLIC_PROFILE`.

## Audit and transactions

`ModerationAudit` is append-only and stores structured relational fields:
moderator, action, typed target, optional report, optional reason, plain-text
note, compact previous/new state, UTC timestamp, and operation ID. It does not
store entities, tokens, comments, or JWTs. There is no update/delete API.

The action service changes target state, optionally resolves the report, and
adds the audit in one EF/PostgreSQL transaction. Optimistic concurrency tokens
reject racing moderators; failed changes write no audit. Assignment, review,
dismissal, and action resolution also append their defined audit records.
Domain events and a transactional outbox are deferred until an asynchronous
consumer exists.

## Authorization

`UserRole` is persisted on `User` with `USER` default and `MODERATOR` privileged
value. The JWT service emits the standard role claim from persisted state.
ASP.NET policy `ModeratorOnly` requires the `MODERATOR` role; every queue,
workflow, action, and audit operation uses it server-side. Static controller
checks and frontend-only checks are rejected. Development tests may promote a
generated user through a development-only fixture path; production callers
cannot assign roles.

Anonymous report creation returns 401. Authenticated users may submit reports.
Non-moderators receive 403 from moderation operations. Inaccessible targets are
404 without revealing whether a private object exists.

## API

- `POST /api/v1/moderation/reports`
- `GET /api/v1/moderation/reports` (moderator queue)
- `GET /api/v1/moderation/reports/{reportId}` (moderator)
- `PATCH /api/v1/moderation/reports/{reportId}/workflow` (moderator)
- `POST /api/v1/moderation/actions/hide` (moderator)
- `POST /api/v1/moderation/actions/restore` (moderator)

Queue filters are typed enums plus bounded pagination and `NEWEST`/`OLDEST`;
unknown values return 400 rather than becoming dynamic SQL.

## Security and observability

Controllers bind typed allow-listed requests and resolve identity only from JWT
claims. Target access is validated server-side. Reporter identity appears only
in moderator responses and is limited to stable ID/display information.
Comments render as text and are not logged. Public errors contain no hidden
state, internal exception, or trace ID. Audit records contain no credentials.

Minimum logs record operation ID, action, target type, outcome, and duration;
they exclude JWTs, comments, report notes, and reporter email. Metrics may count
queue size and action conflicts without personal dimensions.

## Future work

Appeals, suspension, strikes, bulk actions, automated spam detection,
AI-assisted moderation, image/OCR moderation, copyright case management,
notifications, moderator analytics, retention policy, and legal data export are
explicitly deferred.
