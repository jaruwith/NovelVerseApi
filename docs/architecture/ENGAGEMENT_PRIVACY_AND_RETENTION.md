# Engagement Privacy and Retention

## Purpose

This document defines engineering guardrails for Epic 12B. It does not claim
compliance with any law. Product counsel and privacy review must approve final
notices, consent requirements, retention periods, legal holds, and data-subject
workflows before production launch.

## Data classification

### Personally linked facts

- engagement sessions linked to verified `UserId`;
- daily viewer uniqueness facts linked to `UserId`;
- existing bookmarks and reading progress;
- exports or erasure job records that identify a requester.

These are private. They are accessible only to the reader where a product
feature requires it, to the owning creator through aggregate-only authorization,
or to a narrowly authorized operational/privacy workflow. Raw User-level
engagement is never a public or creator-facing feed.

### Pseudonymous anonymous facts

- encrypted first-party anonymous subject in an HttpOnly cookie;
- keyed digest of that subject on retained session/viewer facts.

Pseudonymous is not the same as non-personal. The digest must not be logged,
returned to creators, exposed through APIs, or combined with IP/user-agent
fingerprints. It expires with bounded facts and secret rotation.

### Non-identifying aggregates

- daily Story and Episode counts;
- total accepted active seconds;
- completion and qualified-view counts.

Aggregates contain no viewer key. Small-cell suppression is required before
creator segmentation or public presentation to reduce singling-out risk.

## Anonymous identity decision

The server issues 128 bits of cryptographically random entropy inside an
ASP.NET Data Protection-protected cookie:

- `Secure` in production;
- `HttpOnly`;
- `SameSite=Lax`;
- API-scoped path where practical;
- 30-day absolute expiration, not indefinite rolling storage.

The application database stores only an environment-keyed HMAC digest. Cookie
decryption/authentication and HMAC keys are server-controlled and rotatable.
After expiration, deletion, invalid protection, or key retirement, a new
anonymous subject is issued. Rotation intentionally creates a new uniqueness
identity; NovelVerse does not attempt covert continuity.

The frontend never reads, copies, or stores the subject in localStorage. API
requests use `credentials: "include"` for engagement only. Production CORS must
allow only configured first-party origins and credentials. Requests must pass
Origin validation and use JSON/custom idempotency headers; cookie identity does
not grant account authority.

Rejected strategies:

- raw or hashed IP as identity: unstable, shared, privacy-sensitive, and easily
  manipulated;
- IP plus user-agent hash: a weak fingerprint with the same privacy problems;
- canvas/font/device fingerprinting: invasive and explicitly prohibited;
- durable localStorage device ID: script-readable, easily copied, and tends
  toward indefinite tracking;
- mandatory account login: excludes valid anonymous reading;
- no anonymous identity at all: privacy-simple but cannot provide even bounded
  refresh deduplication or daily unique metrics.

## Login and logout

JWT identity is authoritative whenever a valid access token is present. The
client cannot choose between User and anonymous identity or submit `UserId`.

Anonymous history is not merged after login. A merge would require proving that
the browser subject belongs to the account and would enlarge the personal
profile without a product need. An anonymous session that started before login
ends or remains anonymous; a new authenticated session starts after login.

Logout ends the active authenticated engagement session best-effort and clears
the existing auth tokens through the shared client. It does not promote,
rewrite, or reveal anonymous history. The anonymous cookie may remain until its
own expiry so subsequent anonymous reads retain bounded deduplication.

Cross-device uniqueness is not attempted for anonymous users. Authenticated
daily uniqueness naturally spans devices through UserId.

## Collection minimization

Allowed typed data:

- server-resolved Story/Episode/User identifiers;
- server timestamps and UTC date;
- accepted active seconds;
- bounded progress basis points;
- typed content evidence position/revision;
- UUID idempotency keys;
- session state.

Prohibited data:

- raw IP persistence;
- full user-agent strings;
- browser fingerprints;
- access/refresh tokens or JWT claims;
- URLs containing tokens;
- free-form telemetry labels;
- content text, comic images, or video URLs;
- search terms;
- moderation reason, report comments, reporter, or moderator identity;
- arbitrary JSON event payloads.

Remote IP may exist transiently in the web server's in-memory rate limiter and
standard infrastructure access processing. It must not be copied into
engagement rows or application logs. Logging policy must be reviewed separately.

## Retention decision

| Data | Default retention | Reason | End-of-life behavior |
|---|---:|---|---|
| Activity facts | 30 days | Retry audit, correction, short-window analysis, aggregate rebuild | Batch delete by server timestamp; later partition drop if justified |
| Session facts | 90 days | Exact 7/30/90-day creator questions and abuse review | Delete or anonymize through explicit job |
| Daily viewer facts | 90 days | Exact bounded unique calculations | Delete; uniques outside window are aggregate-only |
| Daily non-identifying rollups | 25 months | Month/year trend comparison | Delete by policy unless approved extension |
| Anonymous cookie | 30 days absolute | Deduplication without durable tracking | Expire/rotate; no continuity attempt |
| Existing bookmark/progress | Product state, not engagement retention | Reader-requested Library/resume behavior | Governed by reader-state/account policy |
| Moderation audit | Separate moderation retention | Accountability requirement | Never deleted by engagement retention |

Retention jobs must be observable, idempotent, date-bounded, and tested against
PostgreSQL. A failed job alerts operators but does not block reading.

## Account deletion, export, and erasure capabilities

Epic 12B must make future policy implementation possible:

- query personally linked facts by indexed `user_id`;
- export plain-language session summaries without anonymous or other-user data;
- end active sessions;
- delete or unlink User-linked sessions and daily-viewer facts;
- rebuild daily unique aggregates for affected retained dates;
- retain only non-identifying aggregate counts after unlinking when policy
  permits;
- record the erasure operation without retaining the erased telemetry;
- distinguish an approved legal hold from normal retention.

Existing restrictive User foreign keys mean deletion must be an orchestrated
workflow, not a cascade. Engagement data must not weaken moderation-audit
retention. A legal hold does not silently disable ordinary deletion; it is an
authorized, documented exception with scope and expiry.

Anonymous export or erasure cannot safely rely on a bearer-like raw cookie being
submitted as durable proof. The initial product should offer expiration/reset
of the first-party identifier and bounded automatic deletion. Any anonymous
access workflow requires separate privacy/security review.

## Moderation and visibility

Historical facts are not rewritten when content is hidden. New session/activity
requests re-evaluate current public eligibility. On concealment:

- activity returns the same generic 404 used for inaccessible content;
- the session becomes `CONTENT_UNAVAILABLE` without recording a reason;
- no subsequent active time, qualification, or completion is accepted;
- public aggregates and future ranks exclude the target by joining current
  eligibility;
- facts never contain moderator, reporter, report ID, or reason.

Restoration makes the target eligible for new sessions. Historical aggregates
may become visible again only through an authorized query and current
eligibility. Moderation itself does not create or subtract engagement.

Owning creators may eventually see aggregate history for their own hidden Story
through an authenticated creator-analytics endpoint if product policy approves.
The DTO must label it unavailable generically and must not reveal moderation
reason or actors. Other creators and public clients receive no data.

## Privacy risks and controls

| Risk | Control |
|---|---|
| Cross-site tracking | First-party API cookie, origin allow-list, no third-party identifier |
| Durable fingerprinting | No IP/UA/device fingerprint; 30-day absolute random subject |
| User re-identification in creator analytics | Aggregate-only DTOs and small-cell suppression |
| Token leakage | HttpOnly anonymous cookie; shared JWT client; no token/query/log fields |
| Hidden content metadata leak | Current visibility join and generic 404 |
| Excessive behavioral detail | Typed coarse progress and short fact retention |
| Unauthorized analytics | owner/policy authorization and server-derived target ownership |
| Erasure leaves incorrect uniques | indexed viewer facts plus bounded aggregate rebuild |
| Legal claims exceed implementation | explicit legal-review disclaimer and configurable policy |

## Review gates before Epic 12B production use

1. Approve collection purpose and product/privacy notice.
2. Approve cookie consent classification by deployment region.
3. Confirm production domain/CORS/cookie topology.
4. Approve retention and legal-hold policy.
5. Define small-cell thresholds for creator analytics.
6. Threat-model anonymous cookie theft and rate limits.
7. Validate account export/erasure behavior with real PostgreSQL.
8. Verify logs contain no identifiers, raw IP copies, JWTs, or payloads.
