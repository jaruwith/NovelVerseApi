# ADR: Notifications Delivery Model

- Status: Accepted after independent architecture review
- Date: 2026-08-03
- Baseline: `v1.3.0-alpha.1`

## Context

NovelVerse has committed Community, Social, Publishing, Moderation, and Reader
state but no Notification model or delivery infrastructure. Earlier ADRs
correctly refused to create an outbox without a consumer. Notifications v1 now
provides that consumer, but external channels, preferences, realtime delivery,
and high-fan-out publication remain unapproved and operationally unsupported.

## Decision

Notifications v1 is an authenticated, in-app-only inbox. It materializes six
low-fan-out event families through a transactional outbox and an at-least-once
worker:

1. Reply to my root Comment;
2. first lifetime Like activation by an actor on my Comment;
3. root Comment on my Story or its Episode;
4. first lifetime Follow activation by an actor on my CreatorProfile;
5. terminal outcome of my moderation report;
6. Hide/Restore outcome on my Story, Episode, Comment, profile, or account.

Every v1 event resolves at most one recipient in the source transaction. Actor
equals recipient suppresses Community/Social events. Moderation events are
system-authored and remain deliverable because they communicate authoritative
state; moderator identity and reason are not part of the event.

V1 has no email, SMS, web/mobile push, provider token/address, preference table,
dropdown preview, grouping, realtime transport, or dismissal. The frontend uses
a dedicated `/notifications` page and a polled unread badge.

The current application has no real production route to another member's public
profile. A Follow Notification therefore has no target link in v1; it renders a
safe follower label only and must not use the legacy/mock `/creator/{username}`
surface.

## Trigger decisions

| Candidate | V1 decision |
|---|---|
| Reply, Comment Like, creator-owned root Comment, Follow | Include |
| Report terminal result, target Hide/Restore result | Include with generic safety wording |
| Story Like | Defer until aggregation/preferences are designed |
| New Episode/publication to followers | Defer until high-fan-out delivery is designed |
| Bookmark, Reader progress/history/engagement | Permanently exclude as self-only notification triggers |
| Edit, delete, Unlike, Unfollow | Exclude; they neither create nor retract inbox rows |
| Report receipt/assignment | Exclude; use the moderator queue |

Re-Like and re-Follow by the same actor do not create repeated Notifications;
their lifetime semantic keys prevent toggle spam. New semantic Reply and Comment
IDs remain distinct.

## Channel alternatives

### In-app only — selected

Uses the authenticated application and existing privacy/session boundaries. It
does not collect external delivery data or introduce provider consent, bounce,
unsubscribe, provider retries, or cross-channel dedupe.

### Email, web/mobile push, SMS — deferred

These need addresses/tokens, consent/preferences, templates, provider security,
bounce/complaint handling, cross-channel idempotency, retention, and operations.
Adding an empty provider abstraction now would imply unsupported behavior.

### Realtime browser delivery — deferred

SSE/SignalR/WebSocket adds connection authorization, reconnect, fan-out,
multi-instance backplane, deployment and observability work. A 30-second visible-
tab poll meets current freshness expectations without making exactly-once claims.

## Snapshot decision

Notifications are immutable projection snapshots rather than live content joins.
They may retain a bounded public target title, server-built typed route, and
actor display snapshot. They never retain Comment/Reply body, spoiler content,
report category/evidence, moderation note/reason, moderator/reporter identity,
email, token, IP, or arbitrary text.

Privacy unlink nulls actor identity/display and actor-profile routes. Recipient
unlink removes the inbox and addressed outbox rows. Later target unavailability
uses ordinary generic concealment; the feed does not disclose why a target is
unavailable.

## Preferences and grouping

No user-configurable preferences are essential for a bounded in-app-only v1.
The event set is intentionally small, and no external interruption occurs.
Story Like and publication fan-out are deferred specifically because they would
make preferences or grouping necessary.

V1 stores one row per recipient/event and never rewrites multiple actors into a
group. This keeps dedupe, read state, privacy scrub, and source-time ordering
deterministic. Grouping is a later migration/contract decision.

## Consequences

Positive:

- bounded direct-recipient source transactions;
- stable privacy-safe history across mutable target changes;
- no provider or realtime operational dependency;
- clear path to future channels through versioned events;
- straightforward per-row read state and accessibility.

Trade-offs:

- badge freshness is eventually consistent and can be stale by the poll window;
- no follower publication or Story Like message in v1;
- no per-type opt-out or inbox dismissal;
- distinct actors can still create many Comment Like Notifications for a popular
  Comment; lifetime actor/Comment dedupe prevents toggle spam, and recipient-noise
  metrics determine whether Like needs future grouping/preferences;
- source mutations roll back when their required outbox insert fails;
- processed delivery failures are isolated and retried rather than surfaced to
  the original request.

## Future decisions

Email/push, preferences, grouped actors, high-fan-out publication, realtime, and
cross-channel dedupe each require a new ADR. They cannot be activated by adding
an enum value alone.
