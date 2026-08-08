# ADR: Notifications Transactional Outbox and Worker

- Status: Accepted after independent architecture review
- Date: 2026-08-03
- Baseline: `v1.3.0-alpha.1`

## Context

Notification intent must not be lost after a successful domain mutation, and a
worker outage must not make the API wait on materialization. NovelVerse uses one
PostgreSQL database, EF transactions, deterministic advisory locks, and no event
broker or worker project today.

## Alternatives

| Option | Atomicity | Retry/replay | Complexity | Decision |
|---|---|---|---|---|
| Direct Notification insert in source service | atomic | no durable processing boundary | low but couples inbox projection to every aggregate | Reject |
| In-memory after-commit event | can be lost on crash | weak | low | Reject |
| Transactional PostgreSQL outbox | atomic intent, isolated delivery | durable and observable | moderate | Select |
| Database triggers | atomic | opaque versioning/recipient policy | high operational coupling | Reject |
| External broker first | needs dual-write/outbox anyway | strong after integration | unjustified infrastructure | Reject |

## Decision

The domain mutation and its required typed outbox row commit in one transaction.
An outbox insertion or uniqueness error that is not an idempotent replay rolls
back the mutation. After commit, an at-least-once API-hosted worker materializes
the inbox row. Worker failure never rolls back the domain state.

The worker implementation is isolated behind application/infrastructure
interfaces so a later deployment can host it in a separate Worker Service
without changing schemas or event contracts.

## Event and state model

Every event has a UUID, closed type, positive schema version, source UTC time,
nullable actor, resolved recipient, typed target, aggregate identity/version,
exact 32-byte semantic dedupe hash, and a maximum 4 KiB allow-listed JSON payload.
Unknown types, versions, fields, or enum values are invalid rather than coerced.

Processing fields are `AvailableAt`, `AttemptCount`, `LockedBy`, `LockedUntil`,
`ProcessedAt`, `DeadLetteredAt`, `ProcessingOutcome`, `LastErrorCode`, and
`LastErrorAt`. Last errors are allow-listed codes, never exception text or event
payload.

Database constraints enforce unique dedupe, payload bounds, nonnegative attempts,
valid lock pairs, and mutually exclusive processed/dead-letter states. User FKs
are restrictive and cleaned explicitly by privacy unlink.

An equivalent lifetime Like/Follow dedupe conflict is `ALREADY_NOTIFIED`: the
recreated relationship commits without a second event after canonical identity
comparison. A same-hash/different-identity row is an integrity failure. Schema
version is not a semantic dedupe input.

## Recipient resolution and fan-out

All v1 sources resolve one recipient inside the source transaction and snapshot
only public-safe display/route parameters. The source rechecks recipient account,
profile/target eligibility, and self suppression while holding actor/recipient
advisory locks in ascending UUID order.

The v1 maximum fan-out is one. New Episode/publication notification is deferred;
the worker must never query all followers from a direct-recipient event. A future
fan-out ADR must specify recipient snapshots, batches, checkpointing, preferences,
and high-follower limits.

## Claiming and multi-instance behavior

Each API instance has a random worker instance UUID. A short claim transaction
selects up to 100 eligible rows ordered by `AvailableAt`, `OccurredAt`, `Id` with
`FOR UPDATE SKIP LOCKED`, writes an ownership token and 30-second lease, and
commits. It does not increment attempts or hold the row lock while waiting for
User privacy locks. The owner renews queued/in-flight leases every 10 seconds;
loss of ownership abandons local processing.

Each claimed event is processed with maximum local concurrency four:

1. a guarded start transaction verifies owner/lease, increments `AttemptCount`,
   and extends the lease;
2. begin an ownership-guarded materialization transaction, acquire
   actor/recipient Notification User advisory locks in ascending UUID order, and
   reload the event;
3. recheck current recipient/target/privacy eligibility in that transaction;
4. insert the immutable Notification or record `SUPPRESSED`, set `ProcessedAt`,
   and clear the lease in the same transaction;
5. on failure, an ownership-guarded update schedules retry or dead-letter and
   clears the lease.

The claim query does not lease an event when an earlier nonterminal version of
the same aggregate exists. A dead-letter is terminal and unblocks later versions.
Global ordering is not promised.

## Retry and poison behavior

Configurable defaults:

- poll every 2 seconds with jitter while empty;
- retry after 5 seconds, 30 seconds, 2 minutes, 10 minutes, 1 hour, then hourly;
- dead-letter after the eighth started attempt fails or its lease expires;
- unknown contract/schema or oversized/malformed payload dead-letters immediately;
- transient PostgreSQL/availability failures retry;
- cancellation during shutdown releases through lease expiry rather than being
  counted as a domain failure.

There are eight total guarded processing starts. Failure delays after starts
1-5 are 5 seconds, 30 seconds, 2 minutes, 10 minutes and 1 hour; failures 6-7
wait one hour; failure 8 dead-letters. Invalid contract data dead-letters on
start 1. A crash after a start consumes it; an expired eighth lease is recovered
to dead-letter without a ninth start. A database outage before claim/start commit
consumes no attempt.

A bad event cannot roll back another event or batch. Leases expire after crashes.
Notification unique `SourceEventId` and recipient/dedupe keys absorb an uncertain
commit or retry. This is at-least-once processing with idempotent materialization,
not exactly-once delivery.

## Manual replay

There is no public or moderator HTTP replay endpoint in v1. An operations-only
command may replay a dead letter only after schema validation. It requires a new
operation ID and allow-listed reason code, atomically clears terminal/lease state,
and records a safe operational audit. It cannot change recipient, payload,
dedupe key, event type, or schema version.

## Privacy and lock order

Account deletion first makes the account mutation-ineligible. Privacy then takes
existing social/community actor locks, the shared Notification User lock, ordered
profile locks, and ordered authored-Comment rows. Actor unlink nulls identifying
outbox/inbox columns; recipient unlink deletes every addressed pending,
processed, and dead-letter row. Worker claim commits before acquiring User locks,
preventing row-lock/User-lock inversion. Source services acquire their existing
actor lock, ordered Notification User locks, and only then aggregate locks.

Tests coordinate worker/source/privacy races with real PostgreSQL locks and prove
no identity/body recreation, deadlock, duplicate, or post-unlink materialization.

## Observability and shutdown

Metrics are low-cardinality counts/ages/durations by event type and outcome.
Logs exclude User IDs, snapshots, routes, payload, exception messages, notes,
reasons and credentials. Alerts cover pending age/growth, retry ratios,
dead-letter creation, lease churn, and absent worker heartbeats.

Graceful shutdown stops new claims and completes or cancels bounded work. A
cancelled transaction rolls back; another instance can reclaim after lease expiry.

## Retention

Processed outbox and dead letters have timestamps but no expiry date or automatic
purge. Recipient Notification retention, processed-event retention, dead-letter
retention, legal holds, and purge ownership require policy/operations approval.
Independent retention is why Notification `SourceEventId` is unique but not an FK
to an outbox row.
