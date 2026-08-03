# ADR: Community Pagination and Rate Limits

- Status: Accepted; policy-neutral retention blocker closed
- Baseline: `v1.2.0-alpha.1`
- Scope: Community v1

## Context

Discussion traffic is write-heavy and adversarial compared with content reads.
Offset pagination becomes unstable as Comments are inserted or removed, recursive
Reply loading is unbounded, and the existing general social-mutation limit does
not distinguish posting from inexpensive Like toggles. Community needs explicit
read and mutation budgets before implementation.

## Decision: deterministic keyset pagination

Root Comments support `OLDEST` (default) and `NEWEST`. The stable keys are
`(CreatedAt, Id)` in the requested direction. Replies support `OLDEST` only with
the same key shape. Opaque versioned Base64URL canonical JSON cursors bind target
or thread, parent, sort, page size, timestamp, and ID. They are strictly
validated but not encrypted or signed because eligibility is always reapplied
and the seek tuple grants no authority. A malformed cursor or a cursor reused
for another query returns `400`. Cursors do not expire in v1; an unsupported
version restarts pagination.

The default page size is 20 and the maximum is 50 for roots and Replies. Responses
contain `items`, `nextCursor`, and `hasMore`; they expose neither page numbers nor
total Comment counts. Root items may include the exact count of currently
projectable direct Replies, and every returned item includes an exact Like count
computed for that page. There is no stored counter.

Root and Reply reads are separate one-command projection queries. They load no
entity graph and issue no serialization-time query. Inserts between pages do not
duplicate a previously returned key. State changes may make a later page shorter;
clients must not infer a total.

## Decision: actor-partitioned mutation policies

All policies derive the partition key from the authenticated JWT actor. They do
not store IP or fingerprint identity. Rejected requests produce the existing
`429 application/problem+json` shape with `Retry-After` and commit no Community
side effect.

Initial single-instance, configuration-bound provisional policies are:

| Class | Single token bucket |
|---|---|
| Create Comment or Reply | capacity 5, refill 1 per 2 minutes (30/hour sustained) |
| Edit | capacity 10, refill 1 per minute (60/hour sustained) |
| Delete | capacity 10, refill 1 per minute (60/hour sustained) |
| Like or Unlike | capacity 30, refill 1 per 12 seconds (300/hour sustained) |
| Report | capacity 5, refill 1 per 72 minutes (20/day sustained) |

The existing moderator operational policy remains separate. Community does not
overload the current generic social-mutation limiter because post/report cost and
abuse semantics differ from Like toggles.

Dual chained limiters were rejected because ASP.NET acquisitions are not an
atomic all-or-nothing budget operation. Each class has one bucket, zero queue,
JWT-only actor partitioning, evictable/instrumented idle partitions, and the
bucket's rounded-up replenishment delay as `Retry-After`. Comment and Reply share
one budget. The numbers require focused usability, abuse, and load evidence
before release and are not immutable product constants.

Create Comment and Reply require an `Idempotency-Key` matching
`^[A-Za-z0-9._~-]{1,100}$`. Store its SHA-256 digest, not the raw key, under a
unique `(AuthorUserId, KeyHash)`. The request hash binds actor, operation, target,
parent, normalized body, and spoiler. First success returns `201`; same-hash
replay returns current safe state with `200` and `Idempotent-Replay: true` (or
generic `404` if no longer projectable); changed reuse returns `409`. The record
lives with the Comment, so there is no independently growing idempotency table.
An additional bounded recent query rejects the same normalized body by the same
actor on the same thread and parent within 30 seconds with `409`.

The server rejects a Community JSON body over 16 KiB with `413` before expensive
processing. Normalized Comment text remains capped at 4,000 Unicode scalar values
and 40 lines. Future spam scoring may consume the validated command through an
interface, but Community v1 implements no AI moderation and no persistent IP
fingerprint.

CORS must allow `Idempotency-Key` and `If-Match` request headers and expose
`Retry-After`, `ETag`, and `Idempotent-Replay`; the current allowlist does not.

## Query and response budgets

- root page: exactly one SQL command;
- Reply page: exactly one SQL command;
- create root including lazy thread creation: at most five commands;
- create Reply: at most four commands;
- edit/delete: at most three commands;
- Like/Unlike: at most four commands;
- report plus evidence: at most five commands;
- moderation action plus audit: at most five commands.

At the target fixture, warm root and Reply reads must meet p50 at or below 25 ms
and p95 at or below 100 ms. Ordinary writes target p95 at or below 150 ms;
report/moderation targets p95 at or below 200 ms. A default response has a
measured target of 128 KiB and every page has a hard 256 KiB uncompressed limit.
`pageSize` is an item ceiling: after one bounded query the server may emit fewer
items to satisfy the byte limit, and the cursor uses the last emitted item so no
trimmed candidate is skipped.

The fixture includes 100,000 Comments on one Story, 1,000,000 Comments globally,
5,000 Replies under one root, 1,000,000 Comment Likes, at least 10,000 actors, and
mixed visible, hidden, author-deleted, and account-deleted states. `EXPLAIN
ANALYZE (BUFFERS)` must demonstrate bounded index seeks and no unrelated sequence
scan, unbounded sort, rank/count over a whole thread, graph loading, or N+1.

## Index policy

The baseline schema supplies only integrity and known access-path indexes:
thread target uniqueness; Comment thread/parent/order; author/privacy;
idempotency; bounded duplicate detection; CommentLike user/Comment uniqueness and
reverse lookup; and report-evidence lookup. No body, popularity, permanent count,
blanket visibility, or speculative covering index is approved. Any additional
index requires reproducible before/after plans and write-cost assessment.

## Deployment consequence

The initial in-process limiter is valid only for the existing single API instance.
Before multiple instances can serve Community writes, deployment must use a
distributed implementation preserving the same named policies, actor partitions,
zero queue, limits, and `Retry-After` semantics. Cursors require no shared key
ring. This does not weaken database uniqueness,
idempotency, or optimistic-concurrency controls.

This distributed-limiter decision is a Beta/Production launch gate, separate
from the policy-neutral safety-record model. Neither gate requires a shared key
ring for the strictly validated, unsigned Community cursors.

## Validation obligations

Tests must prove both sort orders, malformed/cross-target/version/page-size
cursor rejection, harmless valid seek-point modification with full eligibility,
boundary
pages, insert/delete/hide churn, maximum page size, exact page-only counts,
one-command reads, every rate class and window, `Retry-After`, rejected-request
atomicity, idempotent replays, key conflicts, rapid duplicate rejection, actor
isolation, payload-size rejection, scale plans, response sizes, and concurrency.
