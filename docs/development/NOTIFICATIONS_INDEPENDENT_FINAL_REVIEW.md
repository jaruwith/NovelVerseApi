# Notifications v1 Independent Final Review

- Review date: 2026-08-08 (Asia/Bangkok)
- Coordinated baseline: `v1.3.0-alpha.1`
- Review type: cumulative implementation and evidence review; not Production readiness approval
- Decision: **REJECTED FOR LOCAL COMMIT**
- Blocking result: fresh full and production npm audits each report one High-severity `nanoid <3.3.17` advisory (`GHSA-2v37-7h3g-55p8`) through `next -> postcss -> nanoid`.

## Review baseline

Backend was reviewed on `feature/notifications-architecture` at
`345da73d1cf0475242ec1457c2a45af3bcbb8a93`, tracking the same upstream commit
with 0 ahead/0 behind. It began with 61 dirty files (22 tracked, 39 untracked),
0 staged files and a clean `git diff --check` result.

Frontend was reviewed on `feature/notifications-architecture` at
`385a1bc960beee1111c7709a5da5db286da0d2ba`, tracking the same upstream commit
with 0 ahead/0 behind. It began with 31 dirty files (13 tracked, 18 untracked),
0 staged files and a clean `git diff --check` result.

SHA-256 was captured for every one of the 92 pre-existing dirty files before
review. Package, lockfile, project and migration inventory hashes were also
captured. The initial scope was Notifications-only; no unrelated feature was
found. The database had 18 applied migrations and the latest migration was
`20260804090851_NotificationsA1MarkAllPerformance`.

## Reviewed inventory

Backend review covered the architecture and three ADRs; independent architecture
review; A1, A2, C and process evidence; domain entities and closed enums;
application contracts; transactional writer and every producer seam; API and
rate limiting; cursor codec; worker claim/start/renew/materialization/retry/dead
letter paths; privacy unlink; moderation paths; EF configuration, both new
migrations and snapshot; focused, integration, performance and process tests;
clean-database and scale scripts; and package/project state.

Frontend review covered product/roadmap decisions and frontend contract;
runtime parser and API client; controller/session ownership; polling; Bell and
shell integration; `/notifications`; filters, keyset pagination and read
mutations; safe routing and rendering; responsive/accessibility behavior; unit
and Browser E2E evidence; package overrides and lockfile; and final evidence.

## Architecture and implementation assessment

The implementation is aligned with the binding v1 boundary: in-app only, the
six closed event types, deferred fan-out/realtime/preferences scope,
transactional outbox, at-least-once hosted processing, versioned strict payloads,
server-derived single recipient/actor, semantic deduplication, bounded leased
worker processing, retry/dead letter, exact read state, HMAC keyset cursors,
polling, privacy unlink, four per-actor rate limits and no public producer,
worker, replay or dead-letter endpoints.

Producer review found no split SaveChanges path. Reply, Comment Like, Story and
Episode Comment, Follow, terminal report outcome, Hide and Restore add outbox
intent in the source transaction. Rollback tests exercise both EF and raw-SQL
source mutations. Like/Unlike/Like and Follow/Unfollow/Follow use approved
lifetime deduplication; visibility events use operation identity; report outcome
uses report version. Display text and mutable timestamps are not dedupe inputs.

The outbox/inbox schema enforces bounded payloads, 32-byte hashes, closed
type/schema/state values, ownership FKs with restrictive deletion, unique source
and semantic keys, bounded attempts, lease pairing, feed/worker/privacy indexes
and `fillfactor=50`. The removed partial unread index is intentionally replaced
by the recipient feed index because Mark All write amplification was the binding
failure and current read plans remain supported. No historical migration was
modified.

Worker review found the intended maximum batch 100, default concurrency 4,
persistent bounded lanes, recipient affinity, guarded start, lease renewal,
ordered advisory locks, a single atomic materialization/finalization CTE,
ownership and database-clock rechecks, poison isolation, bounded retry and
eighth-attempt terminal recovery. Stale owners cannot finalize or overwrite a
terminal state. Cancellation/shutdown leaves recoverable leases.

The process-evidence seam is disabled by default and has no HTTP toggle. It
accepts bounded configuration labels/stages, performs no command execution,
stores no payload, cursor, JWT or key, uses bounded waits, creates observation
tables only in disposable test databases and deterministically kills Release API
children and disposes PostgreSQL containers. Disabled execution follows the
normal materialization path.

Cursor review confirmed canonical Base64URL, version/key ID, current and up to
three previous keys, HMAC-SHA-256, fixed-time MAC and recipient comparison,
recipient/filter/page-size binding, no raw recipient in the token, startup
validation and safe rejection. Runtime OpenAPI contained exactly the four
approved authenticated operations and no producer/worker/replay/dead-letter
surface.

Read and privacy review found recipient-scoped one-command feed/count/mark
operations, cutoff-safe idempotent Mark All, no unread counter row, and coverage
for same/different row, Mark One/All, concurrent Mark All, arrival,
materialization, pagination, exact count and unlink. Unlink serializes with
producers/workers, deletes all recipient inbox/outbox lifecycle states and
scrubs actor identity/snapshots without retaining Comment/Reply bodies or
moderation details. Production account-deletion orchestration remains an
operational gate, not an implementation claim.

Frontend parsing rejects unknown fields/enums, malformed UUID/UTC timestamps,
unsafe routes, invalid cursor shapes and impossible outcome/read combinations.
It renders only React text, uses an internal route allowlist with canonical
single encoding, sends no UserId authority, uses AbortSignal, treats terminal
401 as private-state termination and honors bounded Retry-After. Session and
route generations, request IDs, AbortControllers, per-ID mutation ownership,
independent Mark All state, cursor/filter ownership, a 100-row retention cap,
non-overlapping polling and timer cleanup prevent stale-user callbacks.

Accessibility review combined behavioral component tests with the real Browser
flow: named Bell and controls, exact accessible count with a visual cap,
non-color read labels, grouped filters, semantic headings/list/articles,
busy/error/retry states, focus fallback, keyboard reachability, 44px targets,
390x844 layout and no horizontal overflow.

## Fresh bounded validation

| Validation | Fresh result |
|---|---|
| Backend Release build | PASS; 0 warnings, 0 errors; 1.378 s |
| Notifications focused backend set | PASS 25/25; 57.487 s |
| Full backend suite | PASS 250/250; 195.573 s |
| Model drift | PASS; no pending model changes |
| Checked-in/applied migrations | 18/18; latest Mark All performance migration |
| Runtime API health | PASS 5/5 on Release PID 27464, port 5039 |
| Runtime OpenAPI | PASS; exactly 4 approved Notifications paths, bearer security and 401/429 responses |
| NuGet vulnerable packages | PASS; 0 findings across all projects and transitive packages |
| Frontend test suite | PASS 272/272 (Vitest 268 + Node evidence 4); 3.348 s |
| Frontend lint / typecheck | PASS / PASS |
| Frontend production build | PASS; `/notifications` generated; 6.167 s |
| Full Browser E2E | PASS; 121.097 s total, Notifications flow 39.325 s |
| Notifications Browser flags | all six true |
| Browser mock fallback | `false` |
| npm audit (full) | **FAIL: 1 High** |
| npm audit (`--omit=dev`) | **FAIL: 1 High** |

The Browser E2E used the long-lived PostgreSQL 16 development container, the
fresh Release API and hosted worker, the local Next tree and real JWTs. It proved
all producer families, polling, Bell count, Mark One/All cutoff behavior,
pagination, session A-to-B isolation, terminal 401 cleanup, mobile/keyboard
behavior and `mockFallbackDetected=false`.

## Findings

### Critical

None.

### High

**Security/dependency — current production dependency audit fails.**

- Location: frontend `package-lock.json`, `node_modules/nanoid`; installed path
  `next@16.2.12 -> postcss@8.5.23 -> nanoid@3.3.16`.
- Exact issue: fresh npm advisory data flags `nanoid <3.3.17` under
  `GHSA-2v37-7h3g-55p8` because a zero-size custom generator can loop
  indefinitely. Both full and production-only audits exit 1.
- Impact: the vulnerable package is in the production dependency graph. Direct
  NovelVerse reachability was not demonstrated, but the explicit zero-finding
  dependency gate is no longer satisfied and the advisory is unresolved.
- Required action: in a separately authorized remediation task, apply the
  narrowest compatible dependency/override update without unrelated package
  drift, then rerun tests, lint, typecheck, production build, both audits and
  proportionate real-stack validation.
- Local commit blocked: **yes**.

### Medium

None.

### Low

None.

### Informational

1. Claim, renewal and guarded-start lease times use injected process
   `TimeProvider`; atomic materialization additionally rejects an expired lease
   with PostgreSQL `clock_timestamp()`. Safety fails closed under clock skew, but
   severe host/database skew can delay progress. Production clock-skew
   monitoring belongs in the launch runbook.
2. The accepted throughput numerator uses outbox `processed_at`, captured just
   before the atomic commit, and the reported 100-event p95 is a completion
   cohort spread rather than an external request latency. The margin over the
   approved gates is large and commit inclusion is exercised elsewhere, but the
   evidence must retain this methodology wording.
3. The Notifications E2E summary receives `mockFallbackDetected=false`
   explicitly; confidence comes from its assertion-backed real API, SQL, JWT,
   worker and browser flow rather than that boolean alone.
4. PostgreSQL snapshot constraints enforce normalization/control-character
   bounds while the domain/serializer additionally reject bidi/private-use and
   surrogate text. There is no public raw inbox/outbox write surface; the extra
   application invariant is not duplicated fully as a database constraint.

## Test-quality and documentation trust

High-risk tests contain state assertions that would fail for rollback intent,
duplicate materialization, stale finalization, ninth start, privacy resurrection,
cursor mismatch, rate-limit downstream SQL, Mark All cutoff and frontend session
leakage. Process tests start actual Release DLLs, observe distinct worker owners,
hard-kill processes and assert database terminal state. Timing waits are bounded
and generally poll database facts rather than using optimistic sleeps.

Historical evidence remains intact: the original Mark All failure, original
worker throughput failure, B audit failure, first incomplete C result and
process-harness rationale were not rewritten. Three frontend status sentences
that incorrectly said C still remained were corrected to state that C process
evidence is closed and independent final approval awaits remediation/re-review.

## Reused evidence

Million-row/target-scale fixtures were not rerun. All semantic worker,
materialization, query and performance-script files retained their captured
pre-review hashes; their methodology was re-read and the fresh Release build,
25-test focused set, 250-test full set and full real-stack E2E exercised the same
paths. Existing numeric claims therefore remain supporting evidence, not fresh
measurements: 641.708 valid materializations/s, 150.267 ms 100-event cohort p95,
348.638 ms Mark All 100k p95 and 163.616 ms privacy cleanup p95.

## Accepted limitations and launch gates

The process-local limiter is not reclassified as a code defect. Beta/deployment
gates remain shared cursor-key provisioning/rotation ownership, a compatible
single-instance or distributed-limiter topology, dead-letter ownership/SLA and
manual replay runbook, monitoring dashboards/alerts and production
account-deletion orchestration ownership.

Production gates additionally remain retention/legal-hold policy, backup and
restore proof, database/capacity/fillfactor growth review and the complete
production operational runbook. Notifications v1 is not claimed Production
ready.

## Decision

Architecture, transactional safety, idempotency, privacy, authorization,
multi-instance behavior, bounded processing, frontend/backend contract and
fresh functional evidence pass this review. Local commit approval is nevertheless
rejected because the current production dependency audit has one unresolved
High advisory. No source, migration, project or package/lockfile change was made
during this review.

**NOTIFICATIONS V1 INDEPENDENT FINAL APPROVAL FAILED — COMMIT BLOCKED**

## Focused approval rerun after nanoid remediation

Rerun date: 2026-08-08 (Asia/Bangkok). This section appends the focused rerun;
it does not replace or rewrite the failed review above.

### Delta and evidence-reuse basis

The failed-review baseline and the rerun baseline were compared by dirty path,
tracked/untracked classification and SHA-256. Backend retained the same 62 dirty
paths present after the failed review, with no hash or classification change in
product source, tests, migrations, performance scripts, process harness, project
files or the failed-review document. Frontend retained the same 31 dirty paths.
Exactly two frontend hashes changed:

- `package-lock.json`: `90c8c03e50801ff2c91cb8987639c05e7423b7783ba646ad18c31ce9bfb243f0`
  to `424ea9f75ac1c6102de47f274de05052f52b452b9b900bce80700a46b9ba3036`;
- `docs/development/NOTIFICATIONS_FINAL_FRONTEND_EVIDENCE.md`:
  `68e71d45de3eba95e95b73e93355dc4ac23a6db9e97e6f69077882a30f66b09c`
  to `229af5c7e611bf4eb9ed904f6a60ebd9ca059f4c18d02de9b29cfba38a88ea96`.

All frontend Notifications source, component, controller, parser, API, unit-test
and Browser E2E harness hashes were unchanged. The cumulative architecture,
transaction, dedupe, schema/index, worker, crash, cursor, concurrency, privacy,
moderation, API, rate-limit, frontend state/routing/accessibility, performance and
test-quality findings above therefore remain applicable. Expensive scale fixtures
and the complete C process matrix were not repeated; their implementation and
evidence-producing semantic hashes did not change. The fresh focused backend set
nevertheless reran both executable Release-process evidence tests.

### Dependency-blocker closure

The failed approval discovered `GHSA-2v37-7h3g-55p8` on the production path
`next@16.2.12 -> postcss@8.5.23 -> nanoid@3.3.16`. Both npm audits had failed
with one High finding for `nanoid <3.3.17`. The authorized remediation changed
only the lockfile node's version, registry tarball and integrity hash to
`nanoid@3.3.17`; `package.json` retained SHA-256
`74c701b0ccc2ed1ea4b764f279a30b06fc73d555b22f59a111f4ac681bbf4ce3`.

Lockfile version remains 3 with 551 package entries. Next remains 16.2.12,
PostCSS remains 8.5.23, React and all direct dependencies remain unchanged, and
no package was added or removed. PostCSS's `^3.3.16` range admits 3.3.17. The
resolved nanoid package preserves CommonJS and ESM `nanoid/non-secure` exports,
supports the current Node engine, has no install script or native binary and
retains the MIT license. `nanoid@3.3.16` is absent from the valid resolved tree.

The existing isolated physical-copy `npm ci` proof is reused because its lockfile
hash is exactly the current `424ea9f...a3036` hash and no package file changed
after that proof. It completed without lockfile mutation, with a valid complete
npm tree and zero full or production audit findings.

### Fresh focused-rerun validation

| Validation | Rerun result |
|---|---|
| npm audit (full) | PASS; 0 vulnerabilities |
| npm audit (`--omit=dev`) | PASS; 0 vulnerabilities |
| `npm ls nanoid` / `npm ls --all` | PASS; only nanoid 3.3.17, valid tree |
| NuGet direct/transitive vulnerability scan | PASS; 0 findings in all five projects |
| Frontend `npm test` | PASS 272/272; Vitest 268 once plus Community Node evidence 4 once; 0 skipped |
| Focused frontend Notifications set | PASS 53/53 |
| Frontend lint / typecheck | PASS / PASS |
| Frontend production build | PASS; Next 16.2.12, 122 routes including `/notifications` |
| Backend Release build | PASS; 0 warnings, 0 errors; 1.14 s |
| Focused backend Notifications set | PASS 25/25; 1.0071 minutes |
| Complete backend suite | Reused PASS 250/250 from the failed review; every backend semantic and test hash is unchanged |
| Checked-in/applied migrations | 18/18; 0 pending; latest Mark All performance migration |
| EF model drift | PASS; no pending model changes |
| Release API health | PASS 5/5; PID 35636 on port 5039 |
| Runtime OpenAPI | PASS; exactly the four approved bearer-authenticated Notifications operations; no worker/outbox/replay/dead-letter route |
| Fresh complete Browser E2E | PASS; 120.3 s total; Notifications slice 39.128 s |
| Notifications Browser flags | all six true |
| Browser mock fallback | `false` |

The E2E worker materialization waits were 882 / 1218 / 4 / 344 ms; the real
rate-limit response retained `Retry-After: 59` without a fixed wait. No frontend
semantic source changed during the rerun, so the required single fresh E2E run
was sufficient.

### Harness dormancy and final findings

Normal runtime has no `Notifications__ProcessEvidence` environment setting and
no appsettings override, so the options retain default `Enabled=false`. The
development database has no `notification_process_evidence`,
`notification_sql_evidence` or fault-renamed fixture table. There is one intended
Release API, no alternate/evidence API, no evidence-like child process and no
disposable PostgreSQL container after validation.

Current classification is Critical 0, High 0, Medium 0 and Low 0 for product,
security, dependency and evidence blockers. The informational observations from
the failed review remain informational and unchanged. The nanoid dependency
blocker is closed; there is no remaining local-commit blocker.

### Launch gates retained

Beta/deployment gates remain shared cursor-key provisioning and rotation
ownership; a compatible single-instance or distributed-limiter topology;
dead-letter ownership, SLA and manual replay runbook; monitoring dashboards and
alerts; and production account-deletion orchestration ownership.

Production gates additionally remain retention/legal-hold policy, backup and
restore proof, database/capacity/fillfactor growth review and the complete
production operational runbook. This approval is not a Beta or Production
readiness claim.

### Rerun decision

The only blocking finding from the failed Independent Final Review has been
remediated with the narrow compatible dependency patch. Fresh audits, frontend
validation, bounded backend validation and complete real-stack Browser E2E pass;
semantic hashes support reuse of the cumulative review and scale evidence.
Notifications v1 is approved for reviewed local commits. No commit, push, merge,
tag or staging action was performed.

**NOTIFICATIONS V1 INDEPENDENT FINAL APPROVAL PASSED — READY FOR LOCAL COMMIT**

## Repeat focused approval verification

Repeat verification date: 2026-08-08 (Asia/Bangkok). This section records the
fresh rerun requested after the completed nanoid closure. It preserves both the
original failed decision and the first passing rerun above.

The repeat baseline exactly matched the immediately preceding approval state:
62 backend and 31 frontend dirty paths, staged count zero in both repositories,
expected branches and HEADs, and no dirty-file SHA-256 change. Relative to the
original failed-review baseline, the only non-review-document deltas remain the
approved frontend `package-lock.json` nanoid patch and its factual frontend
evidence update. Backend product/source/test/migration/performance/process-harness
files and frontend Notifications product/source/test/E2E files are byte-for-byte
unchanged, so the cumulative architecture, security, process and target-scale
assessments remain reusable.

Fresh dependency checks again passed: full npm audit 0, production npm audit 0,
valid complete npm tree with only `next@16.2.12 -> postcss@8.5.23 ->
nanoid@3.3.17`, and NuGet direct/transitive findings 0 across all five projects.
The current package-lock SHA-256 remains
`424ea9f75ac1c6102de47f274de05052f52b452b9b900bce80700a46b9ba3036`,
so the isolated `npm ci` reproducibility proof remains applicable.

Fresh frontend validation passed 272/272 (Vitest 268 once plus Community Node
evidence 4 once), focused Notifications 53/53, lint, typecheck and the Next
16.2.12 production build with `/notifications`. Fresh backend validation passed
the Release build with zero warnings/errors and focused Notifications 25/25;
the prior fresh full 250/250 result is reused because every backend semantic and
test hash is unchanged. Database state remains 18 checked-in and 18 applied
migrations, zero pending, zero model drift, with the Mark All performance
migration latest. Release API PID 34828 passed health 5/5, and runtime OpenAPI
still exposes exactly the four approved bearer-authenticated Notifications paths.

One fresh complete real-stack Browser E2E passed in 113.4 seconds; its
Notifications slice took 38.969 seconds. Bell, polling, read state, session
isolation, producer flow and accessibility flags were all true, and
`mockFallbackDetected=false`. The process-evidence seam remained default-disabled,
no observation table or evidence child API existed, and no alternate API or
disposable PostgreSQL remained.

Current product/security/dependency/evidence blocker classification remains
Critical 0, High 0, Medium 0 and Low 0. Beta/deployment gates remain shared
cursor-key provisioning/rotation ownership, compatible limiter/deployment
topology, dead-letter ownership/SLA/manual replay, monitoring/alerts and
production account-deletion orchestration. Production gates additionally remain
retention/legal-hold policy, backup/restore proof, database capacity/fillfactor
growth review and the complete operational runbook. This remains local-commit
approval, not Beta or Production readiness approval.

**NOTIFICATIONS V1 INDEPENDENT FINAL APPROVAL PASSED — READY FOR LOCAL COMMIT**
