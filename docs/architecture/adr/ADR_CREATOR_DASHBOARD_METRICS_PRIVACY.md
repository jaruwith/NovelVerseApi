# ADR: Creator Dashboard Metrics and Privacy

- Status: Accepted
- Date: 2026-07-29
- Scope: Epic 13B fixed performance snapshot

## Context

The Engagement Foundation provides server-timestamped sessions, accepted
activity facts, daily privacy-safe viewer facts, and Story/Episode daily
rollups. Social and Bookmark relationships provide current truth but no removal
history. Creator analytics must not expose identities or imply precision the
foundation cannot support.

## Decision

### Period and output

Use seven complete UTC calendar days excluding today, compared with the
immediately preceding seven complete UTC days. Return numeric current, previous,
absolute-change, and percentage-change values only. Do not return a mini-series,
sparkline, chart, arbitrary range, or drill-down.

### Metrics

- qualified views: sessions whose server qualification transition is in the
  period;
- unique viewers: distinct verified UserId/protected anonymous digest among
  qualified sessions across all owned content in the period;
- active read seconds: server-accepted activity seconds in the period for
  sessions that qualify in that same period;
- completed sessions: qualified-in-period sessions completed before the same
  period end;
- completion rate: completed sessions divided by qualified views.

The definitions reuse existing NOVEL/COMIC/VIDEO qualification and completion
rules. Authenticated owner activity is excluded. Anonymous owner activity
cannot be recognized without fingerprinting and may remain. Authenticated and
anonymous identities are never linked.

### Inclusion

Owner performance includes historical eligible engagement for currently hidden
or archived, non-deleted owned content. Hidden content is clearly marked and
cannot collect new public engagement. Deleted content is excluded. Draft
content has no public performance.

### Suppression

Return aggregate-only output. If a period has:

- zero distinct qualified viewers: return exact zero and `NO_ACTIVITY`;
- one through four: suppress the whole performance group;
- five or more: return the group.

The fixed threshold is `k=5`. Suppression returns `null` values plus structured
`SMALL_CELL` metadata. If either comparison period is suppressed, rates and
deltas are suppressed. This grouped rule reduces differencing across fields.
Five is the initial engineering minimum because it blocks single-person and
trivial two-to-four-person cells while retaining utility for small creators.
Product/privacy review may raise it; lowering it requires a new reviewed
decision.

Current follower, Like, and Bookmark relationship counts remain exact for the
owner, but identities, event history, and churn are absent.

## Alternatives

1. **Rolling 7×24 hours** — rejected because daily aggregates and uniqueness
   use UTC dates and a rolling boundary complicates reconciliation.
2. **Include the incomplete current day** — rejected because comparison periods
   would have unequal maturity and unstable deltas.
3. **Creator-local calendar days** — deferred because no authoritative creator
   timezone is persisted and shifting existing UTC uniqueness is misleading.
4. **No suppression** — rejected due to small-cell and differencing risk.
5. **Suppress only completion rate** — rejected because exact neighboring
   metrics could reconstruct the cell.
6. **Per-Episode metrics** — deferred to Epic 16 because small targets raise
   re-identification and query-cost risk.

## Consequences

- Dashboard performance is intentionally less detailed than Creator Analytics.
- UTC must be explicit in labels.
- Exact cross-device anonymous uniqueness is not claimed.
- Existing retained facts may be needed for creator-wide distinct identity and
  owner-self exclusion; daily rollups remain reconciliation inputs.
- Any metric that cannot preserve these semantics within the performance target
  is deferred rather than redefined.
- Threshold selection is an engineering minimization choice, not a legal
  compliance statement.

## Invariants

- No viewer identity, digest, IP, UserId, session, or activity row leaves the
  API.
- No liker/follower identity list exists.
- Metric timestamps and boundaries come from the server.
- Completion retains the existing type-specific meaning.
- Snapshot Social counts are never labeled as seven-day metrics.
- Suppressed/unavailable is never rendered as zero.

## References

- [Creator Dashboard Architecture](../CREATOR_DASHBOARD_ARCHITECTURE.md)
- [Engagement Engine Architecture](../ENGAGEMENT_ENGINE_ARCHITECTURE.md)
- [Engagement Privacy and Retention](../ENGAGEMENT_PRIVACY_AND_RETENTION.md)
- [API Strategy](ADR_CREATOR_DASHBOARD_API_STRATEGY.md)
- [Caching](ADR_CREATOR_DASHBOARD_CACHING.md)
