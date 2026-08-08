# Notifications C process evidence harness

Date: 2026-08-08
Scope: test/evidence infrastructure only
Release baseline: `v1.3.0-alpha.1`

## Why it exists

The first Notifications C validation stopped with six evidence gaps. Store-level
tests could not honestly prove two hosted processes, log timing could not identify a
claim owner, and ordinary HTTP tests could not prove a rate-rejected request performed
zero Notification SQL. Timing inference and fabricated intermediate rows were
rejected. This harness supplies deterministic, externally observable proof while
leaving the normal runtime path disabled.

## Boundary and mechanism

`Notifications:ProcessEvidence:Enabled` defaults to false and has no appsettings
entry. Enabling it requires a safe run ID, a safe process label, an explicit bounded
stage list, and a 1-120 second timeout. It is configuration-only process startup state:
there is no controller, route, remote toggle, reflection hook, or production history
table.

The fixture creates two tables directly in its disposable PostgreSQL database; no EF
migration is added:

- `notification_process_evidence` stores only run label, process label, bounded stage,
  event UUID, worker-owner UUID, time, and release bit;
- `notification_sql_evidence` stores only run label, process label, normalized
  operation (`feed`, `unread`, `mark_one`, `mark_all`) and count.

No SQL text, parameter, User ID, Notification ID, payload, cursor, token, HMAC key, or
name is recorded by the SQL observer. Process stdout/stderr remains in memory and is
shown only on abnormal child exit. Temporary working directories live outside the
repository and are deleted by fixture disposal. PostgreSQL Testcontainers and every
child process are owned by `IAsyncDisposable` cleanup.

When disabled, the worker keeps its existing claim and materialization code paths and
does not call the observer. The only production assembly seam is internal. The
evidence-enabled materialization path preserves the same atomic SQL and transaction;
it exposes barriers around, never inside, a committed SQL intermediate state.

## Hosted process and owner proof

`NotificationsProcessEvidenceTests` launches actual Release `NovelVerse.Api.dll`
children on allocated loopback ports. Two enabled hosted workers pause after claim
commit. The fixture compares their event IDs and owner UUIDs with live
`notification_outbox_events.locked_by`, so ownership is not inferred from logs.

The proof includes valid work, a replay whose inbox already exists, a permanently
invalid payload, multiple recipients, a paused stale owner that resumes after the
replacement commits, hard kill of a separate claimant, lease expiry, and takeover by
the surviving process. Assertions require disjoint claims, guarded rejection of the
resumed stale owner, unique inbox rows, one poison dead letter, no lost terminal
event, and a drained queue. The final detailed run used PIDs 25388 and 35320 with
distinct worker-owner UUIDs; their committed materialization observations were 2 and
1 respectively.

## Crash matrix

Executable process termination covers:

1. before claim commit;
2. after claim commit;
3. before materialization/guarded start;
4. after guarded start;
5. before materialization;
6. after the recipient advisory lock;
7. before the atomic materialization command;
8. after the atomic command but before transaction commit;
9. after commit before worker success observation;
10. lease expiry followed by replacement-worker completion;
11. a transient database failure before retry transition, attempt one persistence,
    then successful replacement processing;
12. process death before attempt-eight dead-letter transition and replacement
    completion at exactly attempt eight.

Inbox insert and outbox processed mutation are CTEs in one PostgreSQL command. A
separate committed state between them cannot exist. Killing the connection after the
command but before COMMIT proves both changes roll back; killing after COMMIT proves
replay observes terminal truth without a duplicate. Every recovered valid event has
one inbox row, cleared lease, and one terminal outbox truth.

## Cursor, read, privacy, and rate proofs

- Separate Release API processes with the same current/previous key set cross-consume
  cursors in both directions. Rotation and all binding/tamper failures are HTTP
  assertions. A deliberately mismatched but locally valid process starts and rejects
  a foreign-key-set cursor with 400.
- PostgreSQL integration tests cover concurrent same/different mark-one, mark-all
  orderings, cutoff insertions, worker materialization before/after mark-all,
  mark-all/unlink, pagination/count interleavings and recipient isolation. Statement
  snapshots are asserted without pretending cursors are database snapshots.
- Producer tests execute all eight approved semantic outcomes. The lifecycle matrix
  exercises their strict projections plus AVAILABLE, CLAIMED, RETRY and DEAD_LETTER
  cleanup shapes. Shared lock/writer equivalence is based on the same executed code,
  not a claim that event eligibility rules are identical.
- A Release process uses test-configured limiter capacities through the normal
  middleware. Allowed requests reach SQL, N+1 returns 429 Problem Details and
  `Retry-After`, an independent actor remains allowed, and operation counters plus
  database truth prove zero rejected-request effect.

## Results and safety decision

Process evidence: 2/2 PASS after the retry boundary was added. The exact
clean-database/process regression set: 3/3 PASS. Complete Notifications: 25/25 PASS.
Complete backend: 250/250 twice with zero skipped. Release build has zero warnings and
errors. No migration or dependency change was required.

Security review found no Critical, High, Medium, or Low issue in the harness. It is
not remotely enableable, uses safe bounded labels, never executes fixture-provided
commands, has bounded waits, and always disposes children/containers. An explicit
local configuration with missing fixture tables fails closed rather than pausing a
normal worker silently.

This closes local Notifications C process evidence. It does not supply Production
key distribution, distributed rate limiting, on-call/dead-letter ownership,
monitoring, retention/legal-hold policy, backup/capacity review, or deployment policy.
