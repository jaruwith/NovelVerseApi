# Epic 11 Moderation Foundation

## Architecture

Epic 11 uses normalized `moderation_reports` and append-only `moderation_audits`.
Reports identify `STORY`, `EPISODE`, or `USER` through a typed target and UUID;
the application validates the corresponding relational target and its public
accessibility. Story, Episode, and UserProfile each own an independent
`VISIBLE`/`HIDDEN` moderation state and optimistic concurrency version.

Moderation APIs require the `MODERATOR` policy. The role is persisted on User
and copied into signed JWT role claims. Ordinary authenticated users can submit
reports; anonymous requests receive 401 and non-moderators receive 403.

## Reports and workflow

Reasons are stable enums: SPAM, COPYRIGHT, HARASSMENT, HATE, SEXUAL_CONTENT,
VIOLENCE, SELF_HARM, MISINFORMATION, IMPERSONATION, PRIVACY, and OTHER.
Comments are trimmed plain text with a 1,000-character maximum.

OPEN and UNDER_REVIEW reports are active. A partial unique PostgreSQL index on
reporter, target type, target ID, and reason prevents concurrent duplicates.
Duplicate active reports return 409. Terminal reports allow a later report.
Valid transitions are OPEN to UNDER_REVIEW, DISMISSED, or ACTION_TAKEN and
UNDER_REVIEW to DISMISSED or ACTION_TAKEN.

## Visibility, reader state, and transactions

Hidden Stories and Episodes return the same public 404 as missing content.
Hidden Episodes are removed from lists, counts, and latest-episode metadata.
Episode actions touch their Story timestamp in the action transaction. Profile
concealment does not suspend login and does not cascade to authored Stories.

Bookmarks and progress are retained. Library items add `isAvailable` and a
generic `unavailableReason`; no moderation reason or actor is exposed.
Unavailable progress is omitted so Continue Reading cannot emit a broken link.

State changes, optional report resolution, and structured audits share one EF
Core transaction. Optimistic concurrency conflicts and duplicate actions return
409. There is no audit update/delete API and foreign keys are restrictive.

## Migration and indexes

`20260728061212_AddModerationFoundation` adds roles, moderation state/version fields, reports,
audits, restrictive actor/report foreign keys, the active-report partial unique
index, queue ordering indexes, target lookup indexes, audit lookup indexes, and
visibility-supporting Story/Episode indexes.

The clean-database integration proof starts a disposable PostgreSQL container,
applies every migration from zero, and verifies the moderation tables, target
state columns, restrictive foreign keys, queue/audit indexes, and the
`OPEN`/`UNDER_REVIEW` partial unique index. It then starts the in-process API
against that migrated database, verifies health, creates real identities and
published content, submits a report, performs a moderator Story hide, and
asserts both the state change and matching structured audits. The container is
disposed by the Testcontainers fixture. The normal application startup also
applies the migration to the current development database.

Rollback was reviewed rather than executed against shared development data:
`Down` removes only Epic 11 indexes, constraints, tables, and columns in reverse
dependency order. Rolling back is destructive to moderation history, so it is
appropriate only for a disposable database or an explicit pre-production
rollback; production recovery should prefer a forward migration and preserve
audit/report records.

## API

- `POST /api/v1/moderation/reports`
- `GET /api/v1/moderation/reports`
- `GET /api/v1/moderation/reports/{reportId}`
- `PATCH /api/v1/moderation/reports/{reportId}/workflow`
- `POST /api/v1/moderation/actions/hide`
- `POST /api/v1/moderation/actions/restore`

Public concealment is visible after transaction commit and the next request.
Epic 11 introduces no runtime cache. Raw JWTs and report comments are not logged.

## Security review

Controllers resolve reporter/moderator identity exclusively from signed JWTs.
Targets and workflow fields are typed; sorting is allow-listed; target
inaccessibility is concealed as 404; report input cannot mass-assign reporter,
assignee, status, or audit state. Public DTOs do not include moderation reasons,
reporters, or moderators. The application uses parameterized EF queries.

PostgreSQL/Testcontainers API coverage exercises authentication and moderator
authorization, all documented workflow transitions, duplicate submissions and
moderator races, Story/Episode/profile concealment, retained reader state,
transactional audits, and OpenAPI security/problem contracts. A forced
transaction failure verifies that a pending audit is rolled back. The real
browser workflow covers Story and Episode reporting (including the COMIC
reader), duplicate-report messaging, moderator review/hide/restore, public 404
concealment, safe Library behavior, and regression access after restoration.

## Known limitations and future work

Epic 11 intentionally defers appeals, account suspension, strikes, bulk actions,
automated spam detection, AI-assisted moderation, image/OCR moderation,
copyright workflow, notifications, moderator analytics, retention policy, and
legal-request data export. An outbox can later publish committed audit events.
