# ADR: Notifications Read State and Pagination

- Status: Accepted after independent architecture review
- Date: 2026-08-03
- Baseline: `v1.3.0-alpha.1`

## Context

The private inbox needs cross-device read state, a bounded newest-first feed, and
an unread badge without a denormalized counter or browser authority. Notification
content is immutable after materialization except for privacy scrub; read state
is recipient-owned operational state.

## Decision

Each Notification has nullable `ReadAt`; null is unread. There is one row per
recipient/event and no grouped/dismissed state or permanent unread counter.
Reading and marking all are idempotent server updates scoped by JWT recipient.

The canonical feed order is `(CreatedAt DESC, Id DESC)`. `CreatedAt` is the
source-event occurrence time, so delayed older events appear in their historical
position. Global worker completion order is irrelevant.

## API

| Method and route | Result |
|---|---|
| `GET /api/v1/notifications` | 200 root page with `items` and nullable `nextCursor` |
| `GET /api/v1/notifications/unread-count` | 200 exact derived `long` count |
| `PUT /api/v1/notifications/{notificationId}/read` | idempotent 204 or concealed 404 |
| `PUT /api/v1/notifications/read-all` | idempotent 204 |

All routes require a valid JWT whose User is `ACTIVE` and not deleted, and derive
the recipient only from JWT; a public profile is not required. There is no
public/anonymous read, caller User ID, DELETE/dismiss, total
feed count, page number, ranking, or mark-unread route in v1.

`filter=ALL|UNREAD` defaults to `ALL`; page size defaults to 20 and is capped at
50. Responses are `private, no-store`, bounded below 128 KiB, and use standard
Problem Details for 400/401/403/404/429/500/504. A dedicated two-second request
timeout covers each database operation, propagates cancellation, and returns 504
without an application retry. Rate rejection exposes `Retry-After` and has no
side effect.

## Cursor

The versioned canonical Base64URL cursor contains cursor version, key ID, filter,
page size, last `CreatedAt`, last `Id`, and a recipient binding. It is
HMAC-SHA-256-authenticated with a deployment-shared current/previous key ring.
The binding is an HMAC of the recipient rather than a raw User ID; the entire
canonical payload including key ID is authenticated and compared in constant
time. Labeled HMAC derivation separates the recipient-binding and cursor-MAC
subkeys. Wrong recipient, unknown/retired key, changed filter/page size, invalid
timestamp/UUID, noncanonical encoding, unsupported version, or tampering returns
400. V1 has no independent cursor expiry; retiring a key invalidates its cursors
and the client explicitly restarts from the first page.

Rows use strict tuple comparison matching the selected order. Incremental failure
does not discard prior pages, and retry uses the same cursor.

## Exact unread count

The unread endpoint executes an exact recipient-bounded `COUNT(*)` using a
recipient-leading index and filters `ReadAt IS NULL` from that bounded range. It
is not cached in a User row and cannot drift. UI may display
`99+` visually but its accessible label uses the exact returned count.

Target-scale evidence with 100,000 rows for one recipient must meet the local
latency target before the index design is accepted. If production volume later
invalidates exact counting, a separately versioned bounded-count contract is
required; v1 does not silently approximate.

## Mark semantics

Mark-one updates only an unread row matching both Notification ID and JWT
recipient. An already-read row returns the same 204 without changing its first
`ReadAt`. A missing or other-recipient ID is generic 404.

Mark-all is one set-based statement setting server UTC on all rows for that
recipient with null `ReadAt` visible to the PostgreSQL statement snapshot under
the default Read Committed transaction isolation. Notifications committed after
the statement snapshot remain unread. It returns 204 even when zero rows change.

Opening a target from the Notifications UI explicitly calls mark-one; merely
loading the feed or target through another route does not mark it. The client may
navigate after a bounded mark attempt, but it never fabricates server read state.

## Indexes and command budgets

Required indexes:

- `(recipient_user_id, created_at DESC, id DESC)` for all-feed traversal;
- unique `source_event_id`;
- unique `(recipient_user_id, deduplication_key)`;
- actor-leading privacy-scrub index.

A1 performance closure measured and rejected the original partial unread index.
Changing `ReadAt` made every affected row leave that index, blocked HOT updates,
and amplified the 100,000-row mark-all write. The accepted PostgreSQL layout
therefore omits that partial index and applies `fillfactor = 50` to
`notifications`; fresh target-scale plans prove unread feed/count remain
recipient-bounded and inside their approved gates. This is a measured physical
storage decision and does not change exact count, cutoff, one-command, or
durability semantics.

Feed, unread count, mark-one and mark-all each use exactly one SQL command after
serialization. There are no live target/actor graph loads, per-row queries, or
lazy loading. A target-leading cleanup index is retained only with measured plan
evidence.

## Rate limits

Provisional zero-queue actor-partitioned defaults are feed 60/minute, unread
count 120/minute, mark-one 60/minute, and mark-all 10/minute. Values are
configurable. Public reads do not exist, and worker polling does not pass through
these policies.

## Privacy and sessions

Recipient unlink deletes feed/read state. Actor unlink neutralizes actor display
without changing the recipient's `ReadAt`. Responses never cache publicly. The
frontend invalidates all requests and private state on logout, terminal 401,
same-user re-login, account switch, and route generation changes. No Notification
payload or read state is stored in localStorage, sessionStorage or IndexedDB.

## Consequences

The design is simple, exact, cross-device and rebuild-free. It accepts eventual
badge freshness, has no user dismissal, and makes mark-all races explicit. Any
future grouping, mark-unread, dismissal, approximate counter or retention expiry
requires a new contract rather than overloading `ReadAt`.
