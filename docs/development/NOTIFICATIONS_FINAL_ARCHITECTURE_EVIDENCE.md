# Notifications v1 final architecture evidence

Date: 2026-08-08
Release baseline: `v1.3.0-alpha.1`
Review branch: `feature/notifications-architecture`
Starting HEAD: `345da73d1cf0475242ec1457c2a45af3bcbb8a93`

This document records the cumulative Notifications C validation. It does not claim
production readiness. All Notifications work remains intentionally uncommitted.

## Architecture alignment

The implementation remains aligned with the main architecture, the delivery,
outbox/worker, and read-state ADRs, the independent review, and the A1/A2 evidence:

- the approved closed event set is Reply, Comment Like, root Story Comment, root
  Episode Comment, Creator Follow, terminal report outcome, and Hide/Restore outcome;
- Story Like, New Episode, publication fan-out, realtime delivery, preferences,
  grouping, dismissal, replay UI, dead-letter UI, and retention automation remain
  deferred;
- source mutation and the typed/versioned outbox intent share one PostgreSQL
  transaction;
- the API-hosted worker provides at-least-once processing using bounded claims,
  `FOR UPDATE SKIP LOCKED`, leases, renewal, retry/dead-letter, and guarded
  finalization;
- inbox materialization is idempotent by source event and semantic deduplication
  constraints;
- feed/count/read authority comes only from the authenticated active recipient;
- pagination uses an HMAC-authenticated opaque keyset cursor and read-all uses the
  server request cutoff;
- privacy unlink removes the recipient inbox/outbox identity and scrubs actor
  projections without restoring identity during worker races;
- responses and telemetry avoid Notification bodies, caller IDs, moderator identity,
  notes, evidence, tokens, cursors, and private route data.

No factual contradiction was found that required a product/source correction.

## Fresh cumulative validation

### Build, tests, database, and API

- Release restore/build: PASS, zero warnings and zero errors.
- focused Notifications tests: 25/25 PASS, including two Release-process proofs
  and two new PostgreSQL concurrency/privacy matrices.
- complete backend run 1: 250/250 PASS, zero skipped, 3m17s.
- complete backend run 2: 250/250 PASS, zero skipped, 3m16s.
- empty PostgreSQL 16 release proof: PASS. The test applies all 18 migrations from
  zero, checks downgrade/reapply and model agreement, starts the actual Release API
  and worker, requires five health responses, verifies OpenAPI and the supported
  vertical slice, then shuts down and removes its disposable fixture.
- checked-in/applied/pending migrations: 18/18/0; model drift: 0.
- live OpenAPI exposes exactly four public Notification operations: feed,
  unread-count, mark-one, and mark-all. All require bearer authentication and expose
  no caller `UserId`, producer, worker, replay, dead-letter, or outbox operation.
- NuGet direct/transitive vulnerability scan: zero vulnerable packages.

The integration suites prove source rollback produces no committed intent, successful
source mutation creates a semantic intent, replay/deduplication creates one inbox row,
claims are disjoint between concurrent real PostgreSQL store owners, stale owners
cannot finalize, expired leases recover, poison rows do not starve valid rows, and
privacy unlink wins safely in both tested lock orders. A2 producer tests cover every
approved event family and moderation projection restrictions.

### Fresh target-scale evidence

The disposable target fixture contained 1,000,000 inbox rows globally, 100,000 rows
for the largest recipient, 1,000,000 processed outbox rows, and 100,000 operational
outbox rows, including mixed read state, event types, null/anonymized actors, and
unavailable targets.

| Measurement | Fresh result | Gate |
|---|---:|---:|
| All feed p50 / p95 | 0.022 / 0.033 ms | documented local gate PASS |
| Unread count p50 / p95 | 10.939 / 11.699 ms | documented local gate PASS |
| Mark one p50 / p95 | 0.138 / 0.215 ms | documented local gate PASS |
| Mark all 100k p50 / p95 / max | 312.223 / 348.638 / 349.152 ms | p95 < 500 ms PASS |
| Valid materialization throughput | 641.708 events/s | >= 500/s PASS |
| Worker batch p50 / p95 / max | 140.507 / 150.267 / 156.603 ms | p95 < 1 s PASS |
| Claim 100 p50 / p95 | 4.966 / 6.347 ms | bounded PASS |
| Dead-letter lookup p50 / p95 | 0.028 / 0.036 ms | bounded PASS |
| Privacy cleanup 30-sample p50 / p95 / max | 146.674 / 163.616 / 169.391 ms | < 2 s PASS |

The worker run processed 5,000 valid events, 100 duplicates, and one poison event,
leaving no pending work. The dedicated mark-all proof retained the post-cutoff row as
unread and did not affect unrelated recipients. The instrumented 100k-row mark-all
plan reported approximately 52.4 MB WAL; this is operational capacity evidence, not
the latency gate sample.

Fresh plans use recipient-bounded indexes for All/Unread feed, unread count, mark-one,
worker claim, dead-letter lookup, materialization/dedupe, and recipient privacy
cleanup. No unexpected global sort or global scan was found. Actor privacy used a
sequential scan only in the deliberately artificial 95%-selectivity fixture. The
`fillfactor=50` table decision and absence of the former unread index remain justified
by the measured 100k-row update behavior; storage growth must be monitored.

## Security and privacy result

The existing focused and real-stack coverage passes foreign-ID concealment,
recipient-bound cursor/filter/page-size/MAC checks, caller-ID rejection, active-user
eligibility, safe target projection, moderator/note/evidence exclusion, unavailable
targets, actor anonymization, cross-user feed isolation, and privacy cleanup. Cursor
unit evidence covers canonical Base64URL, tamper rejection, unknown key ID, recipient
binding, filter/page-size binding, and current/previous-key rotation. Logs observed in
the Notifications implementation contain only bounded classifications and aggregate
performance values.

No Critical, High, or Medium code finding was discovered. The validation gaps below
are release-evidence blockers, not demonstrated implementation vulnerabilities.

## Observability

Low-cardinality instruments exist for pending count, oldest pending age, processed,
retry, dead letter, duplicate, suppression, cursor failure, rate-limit outcome,
mark-one outcome, privacy rows, producer outcome, materialization/feed/unread/batch
latency, response bytes, mark-all rows, and worker batch size. Worker logs use bounded
stage/classification values and do not log IDs or payloads.

Operational dashboards, alert thresholds, exporter wiring, on-call ownership, and
dead-letter SLA are not defined in repository policy. Their absence is a Beta or
Production launch gate, not a local source defect.

## Notifications C process-evidence closure

The earlier C review correctly stopped rather than infer process ownership from logs
or timing. The new default-disabled harness closes those gaps with actual Release API
children and PostgreSQL-observable barriers. The companion
`NOTIFICATIONS_PROCESS_EVIDENCE_HARNESS.md` records its trust boundary and matrix.

- Two Release API processes used distinct PIDs and worker owner UUIDs against one
  PostgreSQL 16 fixture. Each paused after claim commit on a different event; the
  live `locked_by` values matched the respective owners. Valid work drained once,
  a pre-materialized replay did not duplicate the inbox, and a poison event reached
  dead letter without starving the queue. A paused original owner resumed only after
  a replacement committed and was rejected by guarded start; a separate hard-killed
  claimant crossed the lease deadline and the surviving hosted worker recovered its
  abandoned event.
- Process termination was exercised before claim commit, after claim commit, before
  and after guarded start, before materialization, after the advisory lock, before
  the atomic materialization command, after that command before commit, and after
  commit before worker success observation. The inbox insert and processed-state
  mutation are one PostgreSQL statement inside one transaction, so their proposed
  externally committed intermediate states are unreachable; termination before
  commit rolls both back. Retry attempt one and attempt-eight dead-letter transition
  boundaries were also killed and recovered deterministically.
- Two Release HTTP processes cross-consumed opaque cursors A-to-B and B-to-A. A
  previous-key issuer was accepted by a current-plus-previous-key replica. Unknown
  key, MAC tamper, recipient/filter/page-size mismatch, and noncanonical Base64URL
  returned 400. Two locally valid replicas with mismatched key sets both started and
  rejected each other's cursor, making shared replica key provisioning an explicit
  deployment gate rather than a startup cluster-discovery feature.
- Real PostgreSQL read tests cover same-row and different-row concurrent mark-one,
  mark-one/mark-all orderings, mark-all/mark-all, before/after-cutoff insertion,
  worker materialization on both sides of mark-all, mark-all/unlink, feed pagination
  and unread-count interleavings, recipient isolation, and exact eventual unread
  truth. PostgreSQL statement snapshots mean an already-issued page
  is a valid snapshot while the next request observes newly committed read state;
  cursors remain keyset positions, not snapshot tokens.
- Every A2 event family is produced through executable producer tests. The privacy
  matrix materializes Reply, Comment Like, Story/Episode root Comment, Follow,
  report outcome, Hide and Restore projections, then proves actor scrub and recipient
  deletion across AVAILABLE, CLAIMED/PROCESSING, RETRY and DEAD_LETTER lifecycle
  shapes while preserving unrelated users. Story/Episode create, relationship and
  moderation members share the same ordered Notification User lock and transactional
  outbox writer; their differing source eligibility is separately executed by A2.
- A real Release HTTP process exhausted feed, unread, mark-one and mark-all policies.
  Each N+1 response was 429 Problem Details with positive `Retry-After`; a second JWT
  actor retained an independent quota. A default-off command interceptor recorded
  only normalized operation counts and proved the rejected request invoked no
  downstream Notification SQL. Rejected mark-one kept `ReadAt` null and rejected
  mark-all changed no rows. Worker processing is outside these actor policies.

The first new full-suite attempt exposed a harness registration error: a clean-proof
service provider did not register `IConfiguration`. The seam was narrowed to the
connection string already captured by `AddInfrastructure`; the exact clean-database
plus process tests then passed 3/3 and both complete acceptance runs passed. This
history is intentionally retained.

## Operational launch gates

| Gate | Local commit | Beta | Production | Status |
|---|---|---|---|---|
| Complete C process-level/race evidence above | no | required evidence satisfied | required evidence satisfied | closed |
| Shared cursor key provisioning and rotation procedure | no | required | required | external/open |
| Distributed limiter or single-instance topology decision | no | topology-dependent | required for horizontal scale | open |
| Dead-letter owner, SLA, and authorized manual replay runbook | no | required | required | open |
| Metrics exporter, dashboards, thresholds, and alerts | no | required | required | open |
| Retention duration and legal-hold policy | no | policy decision | required | open |
| Account-deletion orchestration ownership | no | required | required | open |
| Worker deployment topology and graceful rollout policy | no | required | required | open |
| Backup/restore, database growth, and fillfactor capacity review | no | recommended | required | open |

No retention duration, legal-hold model, replay endpoint, or organization policy was
invented. The policy-neutral implementation still avoids Community body snapshots and
scrubs/removes identity according to the approved unlink contract.

## Historical record

Earlier evidence remains authoritative and is not rewritten: A1 first failed its
100k mark-all gate before the fillfactor/index closure; A1 first failed the sustained
worker throughput gate before the worker closure; architecture independent review
findings were resolved; Notifications B first failed full npm audit before the narrow
patch override remediation. This C run preserves that history.
