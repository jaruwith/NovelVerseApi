# Epic 13 Creator Dashboard Independent Architecture Review

Review date: 2026-08-01

Backend baseline: `49cd375eb0a0985cdb4074120131951bd7474fb6`

Frontend baseline: `94c16b5b59b184598c288f034332e02521d1c1c2`

Branch: `feature/creator-dashboard-architecture`

## 1. Review scope

This was an independent review of the uncommitted Epic 13 backend and frontend
implementation, architecture/ADR decisions, executable tests, real-stack Browser
E2E, clean-database proof, target-scale evidence, privacy and security boundaries,
route migration, and documentation. No production behavior, migration, dependency,
or approved architecture decision was changed during the review.

The healthy long-lived development services were retained. The million-row
performance fixture was not rerun because its executable source and evidence files
matched the post-recovery worktree hashes. Its implementation and recorded output
were reviewed directly.

## 2. Architecture alignment

The implementation aligns with the approved single-composite-response design:

- `GET /api/v1/creator/dashboard` is the sole Dashboard API;
- creator authority is the authenticated JWT/current-user `UserId` only;
- every owner-dependent query is scoped by that identity;
- success requires one complete response and there is no partial `200` path;
- the handler executes nine bounded query groups for an eligible creator;
- periods are two adjacent seven-complete-UTC-day, end-exclusive windows;
- small cells use grouped `k = 5` suppression across current and previous values;
- the response is private and uncached, with actor-scoped read limiting and a
  bounded timeout;
- `/creator/dashboard` is canonical and uses the existing authenticated creator
  boundary and shared API client;
- Analytics, AI advice, new publishing behavior, schema changes, and shared
  caching remain outside Epic 13.

Documented intentional limitations remain intentional: Analytics is deferred,
the public Creator Profile is not implemented, Episode-specific attention links
fall back to real Story management, and anonymous owner sessions cannot be
reliably self-excluded.

## 3. Backend assessment

The controller is thin, authenticated, takes no creator/user authority input, and
derives the query identity from `User.GetUserId()`. The handler verifies an active
user and creator-profile eligibility before owner data is requested. There is no
moderator impersonation parameter or alternate cross-owner fallback.

The read-store is scoped, uses one EF Core context, has no `Include`, lazy loading,
or graph traversal, and executes nine sequential, bounded query groups. All SQL
uses EF-translated LINQ or parameterized EF interpolated SQL; no unsafe dynamic SQL
or identifier interpolation was found. Cancellation propagates through every
database call. Recent lists are capped at five, attention is capped at ten after an
eleven-row truncation probe, and attention ordering is deterministic and reason
coded.

The two-second request-timeout policy produces `504` Problem Details and does not
return partial data. The `30` reads/minute actor limiter has no queue and rejects
before the controller/query. Integration evidence proves a rejected request
executes zero Dashboard SQL commands. Successful responses set
`Cache-Control: private, no-store`; no shared response cache exists.

## 4. Metric-semantic assessment

`generatedAt` is one normalized UTC instant used to derive the response windows.
For UTC date `D`, current is `[D-7, D)` and previous is `[D-14, D-7)`. Tests cover
the start-inclusive/end-exclusive boundaries and exclude the incomplete current
UTC day.

Overview, follower, bookmark, and like values are current snapshots. Period
performance comes from retained engagement sessions and accepted activity facts:
qualified views use qualified sessions, unique viewers use the retained
authenticated/anonymous viewer keys, active seconds reconcile accepted facts and
boundary sessions, and completion rate is completed sessions divided by qualified
views. Authenticated owner sessions are excluded. The documented anonymous-owner
limitation is not hidden.

Exact zero remains disclosed as zero. If either current or previous unique viewers
is between one and four, both periods and both deltas are suppressed. Hidden and
archived owned content retains historical performance; deleted content is excluded.
No field meaning was found to conflict across the backend models, OpenAPI,
architecture documents, or frontend display.

## 5. Privacy assessment

The grouped suppression rule prevents current/previous differencing across a
small cell. No viewer, liker, follower, session, digest, IP, activity-fact,
moderator-note, or actor identity is serialized. Hidden Story/Episode/Profile
conditions are represented only by owner-safe state, counts, capabilities, and
reason codes. The frontend does not persist Dashboard payloads in local storage,
session storage, IndexedDB, or a client cache.

Sequential-user and logout paths clear confirmed private state. Terminal `401`
clears the shared session; `403` uses the safe profile/onboarding surface; `404`
is generic; `429` retains only the last complete confirmed response; `504`/`5xx`
retry paths do not fabricate values.

## 6. Security assessment

No authentication bypass, IDOR, cross-owner leakage, static actor state, public
cache confusion, SQL injection, partial timeout response, sensitive Dashboard
logging, open redirect, or capability-href injection was found. Route helpers
construct only local encoded paths from server-confirmed IDs/slugs and backend
capability flags.

Findings by security severity:

- Critical: none.
- High: none.
- Medium: none.
- Low: none with a confidentiality, integrity, authentication, or authorization
  impact.
- Informational: the built-in limiter is process-local; horizontal deployments
  should preserve the intended actor quota at an ingress or distributed boundary.

## 7. Query and performance assessment

The SQL-command counter begins before the HTTP request, captures nine commands,
and verifies the count again after response deserialization. Because the default
`HttpClient` completion mode buffers the response, and the post-deserialization
assertion must remain unchanged, commands triggered during result serialization
cannot escape the proof.

All nine query groups contain the required owner/lifecycle predicates. Period
predicates are end-exclusive, output sorts are bounded, and no N+1, graph loading,
row explosion, static/global actor state, or large activity-fact sequential scan
was found.

The opt-in PostgreSQL 16 fixture excludes container startup, migration, and bulk
seed time from endpoint stopwatches. Ten cold calls clear Npgsql pools; ten warm-up
calls precede 100 warm measurements. The nearest-rank percentile calculation is
valid for both samples, and uncompressed serialized body bytes are a meaningful
API-size guard. The final recorded run produced cold p50 `238.79 ms`, cold p95/max
`514.31 ms`, warm p50 `218.85 ms`, warm p95 `222.86 ms`, warm max `230.68 ms`, a
`9,528`-byte response, and exactly nine commands.

All nine commands were replayed with `EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)`.
Two candidate indexes were tested only in disposable databases and did not improve
the measured plan. No migration or schema residue was left.

One architecture variance remains: the approved dataset describes 1,000 total
Stories with 300 owned by the target creator, while the executable fixture assigns
all 1,000 Stories (and 20,000 Episodes) to the target owner. This is conservative
for target-owner volume but does not reproduce the approved multi-tenant ownership
selectivity. Performance evidence is therefore classified **sufficient with
operational monitoring**, with a follow-up to align or explicitly ratify the
distribution before future performance conclusions are generalized.

The fixture creates a new disposable container and explicit connection string,
applies migrations there, and always removes that container. It cannot silently
target the long-lived development database through application configuration.

## 8. Frontend assessment

The canonical page is inside the existing authenticated creator layout. It calls
the shared authenticated request client with `no-store`; there is no ad-hoc fetch,
BFF, mock response, mock fallback, duplicated authority field, or Dashboard-data
persistence. Server-confirmed values and capability flags drive every action.

Suppressed data never renders as zero, exact zero remains distinct, hidden content
has no public action, and bounded lists are enforced. The component has explicit
loading, empty, error, retry, onboarding, logout, and sequential-creator behavior.
Desktop and mobile preserve one semantic DOM order, headings are ordered, controls
are keyboard-native, and lifecycle/status meanings are textual rather than
color-only.

The runtime parser validates top-level structure plus the core eligibility,
profile, performance, content, severity, target, action, type, status, moderation,
and readiness discriminants. It does not exhaustively validate every nested field
or enum (notably attention reason codes and item visibility). This is a low-risk
contract-hardening gap: an unexpected trusted-server value could render a missing
label, but it cannot grant authority, construct an arbitrary URL, or fabricate a
metric. The frontend evidence wording was corrected to match that executable fact.

## 9. Redirect and legacy assessment

Runtime verification returned:

- `/dashboard` -> `308 Permanent Redirect` -> `/creator/dashboard`;
- `/dashboard/analytics` -> `307 Temporary Redirect` ->
  `/creator/dashboard`.

These statuses match the approved permanent/one-release compatibility strategy.
Browser E2E proves canonical reload stability and no loop. All destinations are
fixed local paths, so there is no open redirect. The removed Dashboard route
modules and `DashboardPages.tsx` have no remaining import, and no Creator Dashboard
production module imports the legacy mock data.

Comments and settings intentionally have no redirect because there is no honest
canonical destination. One pre-existing reader-advertisement wireframe CTA still
links to `/dashboard/settings`; removal of that page makes this demo CTA resolve to
the generic not-found route. It is outside the Creator Dashboard surface and does
not reinstate the mock Dashboard, but it should be resolved by the Account Settings
owner rather than mixed into Epic 13.

## 10. Test evidence

Independent validation results:

- Creator Dashboard filter: 25 passed, 0 failed, 0 skipped. This consists of the
  24 functional focused cases plus the opt-in scale evidence gate, which returns
  without running the million-row fixture when its environment flag is absent.
- Exact runtime OpenAPI test: 1 passed, 0 failed, 0 skipped.
- Full backend suite: 169 passed, 0 failed, 0 skipped.
- Full frontend suite: 102 passed across 16 files, 0 failed.
- Frontend lint: passed.
- Frontend typecheck: passed.
- Supported production build: passed from a physical isolated copy; the live
  development process/build tree was not touched.
- Full real-stack Browser E2E: passed in `43.64` seconds against real PostgreSQL,
  the Release API, real frontend, and real JWT, with `mockFallbackDetected: false`.

Backend automation covers authorization/eligibility, isolation, empty/mixed and
lifecycle states, period boundaries, all metric sources, owner exclusion,
suppression, Social snapshots, attention/capabilities, limiter, timeout, cache
headers, OpenAPI, nine-command count, target scale, EXPLAIN, and clean database.

Frontend automation covers loading, empty/populated, zero/suppressed, lifecycle,
errors, logout, creator switching, redirects, accessibility, responsiveness,
bounds, and no mock fallback. Browser evidence covers legacy redirects, empty and
populated creators, NOVEL/COMIC/VIDEO, four-to-five suppression, hidden/archived/
deleted semantics, owner isolation, terminal `401`, `403` onboarding, `429`,
logout, responsive/accessibility smoke, and full platform regression.

Acceptable executable-coverage limitations are a missing dedicated
moderator-role negative endpoint case (the endpoint has no impersonation input)
and a missing dedicated post-confirmed-response `504`/`5xx` retention component
case (the reviewed state transition preserves the response, while initial safe
error/retry and post-confirmed `429` are automated).

## 11. Clean-database assessment

The full backend suite executed the clean-database Release proof. It creates an
empty PostgreSQL 16 container, applies all 12 checked-in migrations from zero,
proves none pending, starts the actual Release API DLL on an ephemeral loopback
port, requires five consecutive health `200` responses, and runs the real smoke
script.

It proves Creator A/B isolation, mixed NOVEL/COMIC/VIDEO and lifecycle states,
current/previous metrics, Social/Bookmark snapshots, the four-to-five suppression
transition, private/no-store, limiting, and graceful shutdown. Its explicit
disposable connection configuration and cleanup prevent modification of the
long-lived development database.

## 12. Hydration-warning disposition

`DISCOVERY-UX-001` is unrelated to Epic 13. The exact primary warning is:

> Hydration failed because the server rendered text didn't match the client. As a
> result this tree will be regenerated on the client.

It occurs on the public `/` Discovery route with URL-backed search state. The
diagnostic identifies `PublicHome` and the `sort` select, where the server renders
`เผยแพร่ล่าสุด` but a query-bearing first client render inserts/selects
`ความเกี่ยวข้อง`. `PublicHome` initializes state with `readUrl`; that function
returns an empty default during SSR but reads `window.location.search` during the
first client render. The responsible file was last changed by the pre-Epic-13
Discovery baseline and has no Epic 13 diff. The two recovery warnings were two
observations of this same mismatch. It does not affect Dashboard correctness and
is not a general release blocker based on the passing full E2E, but it should be
fixed separately under `DISCOVERY-UX-001`.

## 13. Findings by severity

| ID | Severity | Classification | Finding |
|---|---|---|---|
| E13-FE-001 | Low | Architecture concern | Runtime parsing does not validate every nested Dashboard enum/field. |
| E13-LEGACY-001 | Low | Harmless to Dashboard; follow-up | A pre-existing reader-ad demo CTA still targets removed `/dashboard/settings`. |
| E13-PERF-001 | Informational | Architecture concern | Scale fixture uses 1,000 target-owned Stories instead of the approved 300-owned/700-other distribution. |
| E13-COV-001 | Informational | Acceptable limitation | No dedicated post-confirmed `504`/`5xx` retention test. |
| E13-COV-002 | Informational | Acceptable limitation | No moderator-role-specific negative endpoint test; static authority boundary is conclusive. |
| DISCOVERY-UX-001 | Informational | Unrelated follow-up | Pre-existing public Discovery URL-state hydration mismatch. |

Critical: none. High: none. Medium: none. Release-blocking Low findings: none.

## 14. Accepted limitations

- Anonymous owner engagement cannot be identified and self-excluded reliably.
- Public Creator Profile delivery is outside Epic 13.
- Episode-specific attention navigation is limited to the real Story management
  route until a safe Episode management route exists.
- Analytics, charts, drill-downs, cohorts, exports, and AI advice are deferred.
- No new index or migration is justified by the recorded target-scale plans.
- The application-level read limiter is process-local and needs operational
  coordination if the API is horizontally replicated.

## 15. Required follow-ups

1. `E13-FE-001`: extend runtime parsing/tests for nested reason, visibility,
   suppression, primitive, and collection-item fields without changing the API.
2. `E13-PERF-001`: align the fixture to 300 target-owned/700 other-owned Stories,
   or formally document and approve the more owner-heavy substitution; monitor the
   two largest aggregate groups in production-like telemetry.
3. `E13-LEGACY-001`: assign the reader-ad `/dashboard/settings` CTA to the Account
   Settings owner and remove the stale legacy target when an honest route exists.
4. `DISCOVERY-UX-001`: make public Discovery's first client render use the same
   URL-state snapshot as SSR, in a separate non-Epic-13 change.
5. Add the two small coverage cases identified in section 10 when hardening the
   contract suite.

None of these follow-ups requires an Epic 13 behavior change before local commit.

## 16. Release blockers

None. No concrete Critical, High, Medium, or release-blocking Low defect was found.
No production-code fix was authorized or required by this review.

## 17. Final review recommendation

Epic 13 is architecture-ready and is approved for local commit. Its backend
authority, privacy, metric, query, timeout, cache, and limiting boundaries are
coherent and executable; the frontend preserves those boundaries and removes the
competing Dashboard mock; the real-stack and clean-database proofs pass. The listed
low/informational items should remain separately traceable and must not be hidden by
rewriting the approved architecture or historical performance measurements.
