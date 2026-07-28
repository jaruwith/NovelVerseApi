# ADR: Moderation target and visibility strategy

Status: Accepted for Epic 11 implementation

## Decision

Use typed polymorphic target identity (`TargetType`, `TargetId`) for reports and
audits, direct reversible moderation fields on Story/Episode/UserProfile,
structured relational append-only audits, persisted `UserRole` emitted as a JWT
role claim, policy-based moderator authorization, and 404 public concealment.

## Options evaluated

### Target modeling

- **Type + ID:** selected. One workflow and extensible queue; target existence
  is validated transactionally in application code. It cannot have a native
  polymorphic foreign key.
- **Nullable foreign keys:** strong FKs but sparse rows, target-count checks,
  wider indexes, and every new target changes schema/contracts.
- **Target-specific tables:** strongest typing but duplicates workflow,
  concurrency, queue, and audit behavior.
- **Shared interface/value object:** useful domain vocabulary but does not
  provide relational integrity by itself. Used only as typed enums/validators,
  not a speculative abstraction.

### Moderation state

- **Fields on each target:** selected for fast, explicit public predicates and
  straightforward restore/concurrency behavior.
- **Separate state table:** uniform but polymorphic, join-heavy, and easier to
  omit accidentally from public queries.
- **Archive/delete reuse:** rejected because author lifecycle and moderation
  intent, audit, reader references, and restoration differ.
- **Visibility policy service:** selected as application/query policy, backed by
  direct state fields; it does not replace persisted state.

### Audit

- **Structured relational rows:** selected; searchable, minimal, typed, and
  append-only.
- **JSON snapshots:** rejected for Epic 11 because complete entity snapshots
  over-collect data and weaken schema guarantees.
- **Domain events:** deferred; no current consumer.
- **Transactional outbox:** future extension when async notifications,
  analytics, or external indexing exist.

### Authorization

- **JWT role + policy:** selected, with the claim generated only from persisted
  server state.
- **Static role checks:** rejected as scattered and difficult to audit.
- **Separate moderator table:** unnecessary for one role and complicates token
  issuance; future moderator metadata can be additive.

### Public concealment

- **404:** selected to avoid confirming hidden/private target existence.
- **410:** leaks former availability.
- **Explicit unavailable:** appropriate only for the authenticated Library's
  additive generic availability contract, not public endpoints.

## Consequences

Report target FKs are validated in the service rather than by PostgreSQL, while
reporter/moderator/report references retain restrictive FKs. Partial uniqueness
and optimistic concurrency protect races. Public queries must use the central
visibility predicates. No cache layer exists, so committed concealment is
visible on the next request.

User-profile hide affects only the public profile and never login or authored
Stories. Episode actions touch the owning Story discovery timestamp.

Future target types, appeals, outbox consumers, automated signals, and external
search invalidation can extend the typed contracts without changing existing
report identity.
