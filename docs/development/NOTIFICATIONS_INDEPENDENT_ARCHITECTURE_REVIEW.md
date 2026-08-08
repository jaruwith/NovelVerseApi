# Notifications v1 Independent Architecture Review

- Review date: 2026-08-03
- Baseline release: `v1.3.0-alpha.1`
- Backend baseline: `345da73d1cf0475242ec1457c2a45af3bcbb8a93`
- Frontend baseline: `385a1bc960beee1111c7709a5da5db286da0d2ba`
- Decision: Passed after documentation corrections; implementation may begin
- Scope: Architecture review only; no source, migration, test, package, workflow,
  configuration, commit, push, merge, or tag was created

## Baseline and reviewed material

Both repositories were on `feature/notifications-architecture`, matched their
upstreams at 0/0, and had zero staged files. The review began with exactly seven
intended documentation paths: four new backend architecture/ADR documents, one
new frontend contract, and factual roadmap/product-decision edits. There were 16
checked-in/applied migrations and no pending model change.

The review read the architecture package and traced the real implementation of:

- `CommunityPersistence` root/Reply raw-SQL transactions and idempotent replay;
- `CommunityInteractionService` Comment Like transaction and advisory locks;
- `SocialEngagementService` Creator Follow transaction and advisory locks;
- `ModerationReportService`, `ModerationActionService`, and
  `ModerationRepository` transactions, report state, audits, operation replay,
  and optimistic concurrency;
- `SocialPrivacyService` account unlink order and set-based cleanup;
- Story/Episode publishing unit-of-work transactions (deferred producers);
- Identity ACTIVE/deleted eligibility and the shared scoped DbContext;
- frontend authentication/session generation, Community request isolation,
  real route builders, `GlobalHeader`, and legacy/mock `/following` and profile
  surfaces.

Every included producer can atomically persist an outbox intent with its source
fact. Community raw-SQL creation requires an explicit outbox insert/flush before
its existing commit; Reply must additionally project the root author's identity.
Those are expected implementation changes, not architectural blockers.

## Findings and corrections

No Critical or High finding was identified.

### Medium findings closed during review

| ID | Location | Finding and risk | Required correction | Closure |
|---|---|---|---|---|
| NAR-001 | Main architecture: transaction/privacy flow | Proposed User locking did not reconcile with existing source actor/profile/Comment lock order, leaving deadlock and post-unlink delivery ambiguity | Define one lock hierarchy, pre-resolve then recheck recipients, and require both race orderings | Existing domain actor lock → ordered Notification User locks → aggregate locks; privacy order and tests are now explicit |
| NAR-002 | Main architecture and outbox ADR: dedupe | Lifetime Like/Follow dedupe could make a legitimate re-Like/re-Follow hit the required-intent uniqueness rule and roll back the relationship | Distinguish equivalent lifetime suppression from collision/conflict | `ALREADY_NOTIFIED` commits the relationship without a new intent only after canonical identity comparison; hash mismatch fails |
| NAR-003 | Main architecture and outbox ADR: worker | Batch 100/concurrency four mixed leases, row locks, renewal, and attempts without a coherent state transition | Define claim, ownership renewal, guarded start, materialization, retry, crash, and eighth-attempt behavior | Two-phase lease model and exact attempt schedule are documented; stale ownership cannot finalize |
| NAR-004 | Read ADR/main API | Cursor had no key rotation/key ID decision, and APIs omitted the repository's established timeout/504 contract | Define key ring, startup validation, verification/rotation, expiry decision, two-second cancellation and 504 | Current/previous HMAC key ring, no independent expiry, explicit restart, and 504 are documented |
| NAR-005 | Main/frontend delivery contract | Follow payload proposed a route to a public follower profile, but the only matching frontend route is legacy/mock | Do not create a production link to a mock surface | Follow Notification route is null until a real profile route is separately approved |
| NAR-006 | Main event/transaction scope | A Hide action may resolve one report and change visibility in one transaction, producing two semantic events; multi-reporter behavior was implicit | Bound intents per transaction and define report ownership/terminal semantics | Moderation may emit exactly two one-recipient events; each report independently notifies only its linked reporter |
| NAR-007 | Main performance plan | Feed/count had p95 targets, but p50, privacy cleanup, dead-letter lookup, worker claim, sample rules, and mark-all evidence bounds were incomplete | Add objective pass/fail thresholds and distinguish local evidence from production limits | Complete thresholds and the accepted 100,000-row current-stage evidence ceiling are documented |
| NAR-008 | Frontend contract: polling/session | Fixed polling versus feed refresh, overlap, per-scope backoff, and cross-tab logout behavior could create storms or stale private state | Specify one fixed poll, coalescing, independent backoff, storage-event invalidation, and 504 handling | Count-only fixed polling and exact session/request behavior are documented |

Each Medium finding blocked implementation until corrected. None remains open.

### Low findings closed during review

| ID | Location | Finding | Closure |
|---|---|---|---|
| NAR-009 | Main observability | Suppression, duplicate, lease recovery, privacy, cursor, polling-429 and mark-all metrics were incomplete | Low-cardinality metric set and safe exception classification expanded |
| NAR-010 | Main rate limits | JWT partition semantics were correct but bounded partition memory was not executable | Idle eviction/bounded-memory proof is now required; incompatible operations remain separate |
| NAR-011 | Main/frontend snapshots/routes | NFC/plain text and “relative route” did not enumerate control safety or real route families | Community-equivalent control rejection and exact Story/reader route allowlist added |
| NAR-012 | Delivery phases | One backend package combined too many independently reviewable changes | Backend split into A1 delivery core and A2 producer/moderation completion; privacy and crash proof remain early gates |

### Informational accepted trade-offs

- Comment Like remains included. Lifetime actor/Comment dedupe prevents toggle
  spam, but many distinct actors can still create inbox noise. Metrics determine
  whether a later grouping/preferences ADR is needed; no silent recipient cap is
  invented.
- Mark-all and privacy cleanup are recipient-indexed and set-based but cannot have
  a permanent cardinality bound while retention policy is unresolved. The local
  evidence ceiling is 100,000 affected rows; retention remains a production gate.
- The API-hosted worker increases API deployment coupling but is acceptable at
  current scale because PostgreSQL leases coordinate replicas and the worker
  boundary is movable without schema/contract change.
- No dropdown preview is accepted for v1; the dedicated page and bell avoid a
  second state/pagination/accessibility surface.
- Process-local recipient rate limiting is acceptable for implementation and
  local evidence; horizontally scaled production requires an equivalent
  distributed strategy.

## Result by architecture area

- **Product scope:** coherent six-event, in-app-only, low-fan-out boundary; no
  essential single-recipient event is missing.
- **Atomicity:** source fact and required intent share the producer transaction;
  only downstream materialization failures are isolated.
- **Recipient/fan-out:** recipient is source-resolved, server-derived, rechecked,
  and limited to one per event. A source transaction may contain two bounded
  moderation events.
- **Privacy:** no body/evidence/note/reason/delivery address enters the contract;
  actor scrub and recipient deletion are immediate and race-safe by design.
- **Data model:** immutable content plus nullable `ReadAt` is sufficient; no
  version, `MaterializedAt`, grouping, dismissal, HTML, or unread counter is
  required.
- **Idempotency:** semantic keys, outbox uniqueness, source-event uniqueness, and
  recipient/dedupe uniqueness cover command replay and uncertain worker commit.
- **Worker:** at-least-once two-phase lease processing is coherent; no exactly-once
  claim is made.
- **Read/API:** recipient-scoped, private/no-store, one-command operations with
  exact statement-snapshot mark-all semantics and two-second budget.
- **Cursor:** canonical recipient/filter/page binding with rotatable shared HMAC
  keys and no raw User ID.
- **Frontend:** one authenticated bell/page state owner, count-only fixed polling,
  session/cross-tab isolation, safe route allowlist, no persistence/mock.
- **Operations:** metrics, retry/dead-letter, performance, clean-database, scale,
  security, and real-stack evidence requirements are objective.

## Required implementation evidence

Notifications A1/A2 must make the architecture executable. The binding high-risk
tests include source rollback/commit atomicity, raw-SQL Comment replay, lifetime
Like/Follow recreation, hash collision mismatch, two-event moderation commit,
per-report terminal outcomes, multi-worker disjoint claims, lease renewal/loss,
all crash boundaries, eighth-attempt recovery, invalid schema, unlink/source/
worker races in both orderings, cursor rotation/tamper, timeout cancellation,
statement-snapshot mark-all, cross-tab session switching, polling overlap, route
rejection, no mock fallback, migration from zero, clean Release proof, and target
scale.

Notifications B must not begin until the complete A1/A2 backend contract and
reliability boundary pass. No release may occur until Notifications C cumulative
scale, operations, security, and Browser evidence passes.

## Launch gates and unresolved policy

No decision required to begin implementation remains unresolved. Beta/Production
launch still requires approval for:

- recipient Notification, processed-outbox, and dead-letter retention clocks;
- legal-hold applicability and purge ownership;
- dead-letter operator ownership/SLA and manual-replay procedure;
- monitoring/alert thresholds;
- deployment-shared HMAC cursor key-ring provisioning/rotation;
- distributed rate limiting when horizontally scaled;
- any future email/push, preference, grouping, realtime, or publication fan-out
  architecture.

## Approval

After the corrections above, Notifications v1 is product coherent,
transactionally safe, privacy-safe, bounded for the current stage, idempotent,
operationally viable, compatible with existing foundations, and ready for
implementation. This is not Beta/Production launch approval.
