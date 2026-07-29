# NovelVerse Discovery Engine Architecture

Status: Proposed for Epic 10B implementation
Decision owner: Principal Architecture
Baseline: Epic 9B (`ca911d3`)
Related ADR: `adr/ADR_DISCOVERY_PROJECTION_STRATEGY.md`

## 1. Scope and decision

Epic 10A defines how public Story discovery evolves from the existing Epic 9A
endpoint. It does not implement Search, Popular, Trending, Recommendation,
analytics, caching infrastructure, or a persisted discovery read model.

The next implementation sprint should continue using **direct relational query
projection from the normalized PostgreSQL model**. The public discovery
contract is a logical discovery document assembled by the query layer; it is
not a new database entity. Epic 10B should extend the existing
`GET /api/v1/stories` path, `IStoryQuery`, `StoryQuery`, and
`PublicStoryResponse` rather than creating a parallel endpoint or persistence
path.

This is a deliberate scale-appropriate choice, not a permanent prohibition on
read models. The query boundary and response contract are the migration seams
for a future projection table or external search index.

### 1.1 Approved Epic 10B decisions

- Direct relational projection remains the implementation architecture. Epic
  10B adds no discovery projection table, materialized view, external search
  engine, Redis cache, POPULAR sort, or TRENDING sort.
- `Story.updated_at` is the canonical UPDATED timestamp. Publishing, archiving,
  restoring, or deleting an Episode must touch its parent Story's
  `updated_at` in the same transaction. Reader activity, bookmarks, and reading
  progress must not touch it.
- List/search eligibility requires a PUBLISHED, PUBLIC, non-deleted Story with
  at least one PUBLISHED, PUBLIC, non-deleted Episode. A published UNLISTED
  Story remains directly accessible but is never discoverable.
- Inactive Categories are excluded from public filter choices and public Story
  taxonomy output. Their remaining links do not by themselves make a Story
  undiscoverable.
- `tag` is a normalized textual value, not an ID.
- Epic 10B logs no raw search terms.
- RELEVANCE tiers are, in order: exact title; title prefix; title contains;
  creator display name/slug; normalized Tag; active Category name/slug;
  synopsis fallback. Ties use `updated_at DESC`, then `id DESC`.
- Unsupported sorts, including POPULAR and TRENDING, return 400 shared
  validation Problem Details and never silently fall back.
- Offset pagination remains for compatibility; the additive opaque-cursor
  migration path remains the long-term direction.

## 2. Verified current implementation

### 2.1 HTTP and application contract

`GET /api/v1/stories` is anonymous and currently accepts:

- `categorySlug`
- `tagSlug`
- `languageCode`
- `contentRating`
- `storyType`
- `sort` (`LATEST` or `UPDATED`)
- `page` (default 1)
- `pageSize` (default 20, maximum 100)

It returns `PagedResponse<PublicStoryResponse>`. Invalid pagination, language,
or sort values use the shared validation Problem Details response. The service
performs validation and the infrastructure query performs filtering,
ordering, counting, and projection.

`LATEST` orders by `published_at DESC`, `updated_at DESC`, `id ASC`.
`UPDATED` orders by `updated_at DESC`, `published_at DESC`, `id ASC`. The ID
tie-breaker makes each database snapshot deterministic.

Public list visibility is:

```text
status = PUBLISHED
visibility = PUBLIC
deleted_at IS NULL
```

Direct Story detail and public Episode routes intentionally also allow a
published UNLISTED Story when addressed by creator slug and Story slug.
Discovery lists must not expose UNLISTED Stories.

### 2.2 Current projection

`StoryQuery.ProjectPublic` obtains:

- creator slug and display name from `user_profiles`;
- Story metadata from `stories`;
- active Story-cover delivery URL from `media_assets`;
- published/public/non-deleted Episode count from `episodes`;
- ordered categories from `story_categories` and `categories`;
- ordered tags from `story_tags` and `tags`.

The list executes one count query and a projected page query. EF uses split
queries for category/tag collections, which avoids a category × tag Cartesian
row explosion. This is a bounded query set, not an N+1 query per Story.

### 2.3 Schema and lifecycle

The normalized source of truth already contains:

- `stories`: creator, title, slug, synopsis, language, status, visibility,
  content rating, Story type, reading mode, cover reference, publication and
  lifecycle timestamps;
- `episodes`: Story, title/slug, order, status, visibility, publication and
  lifecycle timestamps, and word count;
- `categories`, `story_categories`, `tags`, `story_tags`;
- `user_profiles`: creator slug and display name;
- `media_assets`: purpose, status, delivery metadata, and soft deletion;
- `story_bookmarks`: unique `(user_id, story_id)`;
- `reading_progress`: unique `(user_id, story_id)` plus recency.

Story `UpdatedAt` changes for Story metadata, taxonomy, publication, archive,
restore, and deletion through the current application workflow. Episode
changes update the Episode timestamp, not the Story timestamp. Therefore
`UPDATED` currently and intentionally means “Story record last updated,” not
“latest Episode activity.” The proposed contract exposes
`LatestPublishedEpisodeAt` separately so product semantics can remain explicit.

Publishing preserves the first `PublishedAt`; restoring an archived Story
returns it to DRAFT and clears `PublishedAt`; republishing assigns a new
publication time. Draft, archived, deleted, and soft-deleted records remain
outside public discovery.

### 2.4 Existing indexes

Relevant indexes include:

- `stories(status, visibility, published_at)`;
- `stories(creator_user_id, status)`;
- unique live Story slug;
- unique Category and Tag slugs;
- join primary keys plus reverse `category_id` / `tag_id` indexes;
- Episode Story, status, visibility, published time, and
  `(story_id, status, visibility, sort_order)` indexes;
- unique creator slug;
- bookmark and progress user/Story uniqueness and recency indexes.

### 2.5 Verified local scale and query plan

On 2026-07-28 the development database contained 72 Stories, 66 Episodes,
66 Story-category joins, 15 Story-tag joins, 6 bookmarks, and 14 progress
records. A read-only `EXPLAIN (ANALYZE, BUFFERS)` of the current latest public
Story query used a sequential scan and top-N sort, returning 20 rows in
approximately 0.05 ms with warm local buffers. PostgreSQL correctly preferred a
sequential scan for this tiny relation. This is not evidence of an index
defect, and it does not justify a maintained projection.

Integration tests use small, purpose-built relational fixtures. Epic 10B must
add a larger deterministic performance fixture before drawing conclusions
about production-scale plans.

## 3. Architecture options

| Option | Consistency | Reads and ranking | Write/update cost | Operations and failure modes | Current suitability and migration path |
|---|---|---|---|---|---|
| A. Direct normalized relational projection | Transactionally current; one source of truth | Good for current filters, bounded aggregates, PostgreSQL text search, and deterministic pagination; complex rankings eventually become costly | No discovery-specific writes | Lowest operational burden; database/query failure is explicit and no stale copy exists | **Selected.** Fits verified scale. Keep a query interface and stable DTO so its implementation can later change |
| B. PostgreSQL view | Current at statement time | Encapsulates SQL but has the same planning and join costs as the underlying query; no independent index | No refresh/write path | Low operations, but EF migration/versioning and view-contract drift add ceremony without a performance gain | Reject now. Consider only if several consumers need an identical database-level projection |
| C. PostgreSQL materialized view | Stale between refreshes | Fast indexed reads and aggregate rankings | Refresh scheduling, locking/concurrent-refresh constraints, unique index, and refresh cost | Refresh failure leaves stale data; deletions/moderation can remain visible until refresh | Reject for public visibility because immediate concealment matters. Possible future analytics feed |
| D. Synchronous `discovery_projection` table | Can be transactionally current if every mutation participates | Fast, filterable, indexable, stable reads | High fan-out: Story, taxonomy, Episode, creator, and media writes must update one row correctly | A failed projection write can block authoritative product writes; missed mutation paths create drift | Reject at current scale. Revisit only after measured query cost warrants the write coupling |
| E. Asynchronous `discovery_projection` table | Eventually consistent | Best database read flexibility and rebuildability | Requires outbox/events, idempotent consumers, retries, backfill, and versioning | Lag, poison events, duplicate delivery, rebuild and monitoring burden; moderation/visibility needs a strict stale-data policy | Reject now. This is the preferred database read-model path if scale later requires denormalization |
| F. External search engine | Eventually consistent | Best language analyzers, fuzzy search, ranking, facets, and horizontal read scale | Outbox/indexer, mappings, reindex, dual operations | Cluster/index availability, lag, mapping changes, relevance tuning, local setup | Future only. Introduce after demonstrated PostgreSQL search or ranking limits, especially for Thai relevance |

## 4. Logical discovery document

The discovery document is the stable application/API projection. Fields are
classified to avoid persisting unjustified duplicates.

### 4.1 Source-of-truth fields

These remain normalized and are projected directly:

| Field | Source |
|---|---|
| `StoryId` / current JSON `id` | `stories.id` |
| `Title` | `stories.title` |
| `Slug` | `stories.slug` |
| `CreatorSlug` | `user_profiles.creator_slug` |
| `CreatorDisplayName` | `user_profiles.display_name` |
| `StoryType` | `stories.story_type` |
| `ReadingMode` | `stories.reading_mode` |
| `Synopsis` | `stories.synopsis` |
| `LanguageCode` | `stories.language_code` |
| `ContentRating` | `stories.content_rating` |
| `Visibility` | `stories.visibility` (PUBLIC in lists) |
| `CoverMediaAssetId` | `stories.cover_media_asset_id` |
| `PublishedAt` | `stories.published_at` |
| `UpdatedAt` | `stories.updated_at` |
| category IDs/slugs/names | category joins |
| tag IDs/names/slugs | tag joins |

For compatibility, retain the current JSON field name `id`; do not rename it to
`storyId` in Epic 10B.

### 4.2 Derived-at-read fields

These are computed in SQL and not stored in Epic 10B:

| Field | Derivation |
|---|---|
| `CoverUrl` | active `STORY_COVER` media contract; null if unavailable |
| `PublishedEpisodeCount` | count of PUBLISHED, PUBLIC, non-deleted Episodes |
| `LatestPublishedEpisodeAt` | maximum eligible Episode `published_at` |
| `LatestPublishedEpisodeId` | deterministic first row by `published_at DESC, id ASC` |
| `LatestPublishedEpisodeSlug` | from the same selected Episode |

The three latest-Episode fields must be selected from one deterministic
subquery so ID, slug, and timestamp cannot come from different Episodes.
They are additive and nullable because a published Story can currently have no
published Episode.

`NormalizedTitle` and `SearchText` are query implementation details, not public
response fields. Phase 1 can normalize parameters and expressions at query
time. A generated/search column is justified only with the Phase 2 index.

### 4.3 Deferred fields that must not yet be stored or returned

- `PopularityScore`
- `TrendingScore`
- `RecommendationFeatures`
- engagement/view/completion counters not backed by an authoritative event
  model
- `ProjectionVersion` and `RefreshedAt` while no persisted projection exists

If a maintained read model is adopted later, it must add a projection schema
version and source-event/refreshed timestamp. Returning fake zero scores would
misrepresent unsupported metrics and is forbidden.

## 5. API evolution

Epic 10B should extend, not replace:

```http
GET /api/v1/stories
```

Proposed complete query contract:

| Parameter | Default | Validation and meaning |
|---|---|---|
| `q` | absent | trim; maximum 100 Unicode scalar values; empty/whitespace is treated as absent; literal wildcard characters are escaped |
| `page` | `1` | integer ≥ 1 |
| `pageSize` | `20` | integer 1–100 |
| `storyType` | absent | existing enum binding |
| `categorySlug` | absent | trim; 1–80 when supplied; exact normalized slug |
| `tag` | absent | trim; 1–80; accept canonical tag slug in Epic 10B (parameter name remains `tag`); retain `tagSlug` as a deprecated alias for at least one release if needed |
| `creatorSlug` | absent | trim; 1–100; exact canonical slug |
| `languageCode` | absent | existing supported values `th`, `en` |
| `contentRating` | absent | existing enum binding |
| `sort` | `LATEST` | `LATEST`, `UPDATED`; `RELEVANCE` only when non-empty `q`; `POPULAR` and `TRENDING` remain validation errors until implemented |

Unknown or unsupported sort values return 400 validation Problem Details.
Unknown filter values return an empty page when syntactically valid, rather
than disclosing whether a private resource exists. Invalid format/length returns
400. A whitespace-only `q` behaves exactly like no `q`.

Current clients remain compatible because existing defaults, fields,
pagination envelope, enum casing, and sort behavior remain unchanged. New
response fields are additive and nullable. OpenAPI must enumerate supported
sort values rather than accepting undocumented strings.

### 5.1 Ranking definitions

| Sort | State | Required data and order |
|---|---|---|
| `LATEST` | Supported now | Story `PublishedAt DESC`, `UpdatedAt DESC`, `Id ASC` |
| `UPDATED` | Supported now | Story `UpdatedAt DESC`, `PublishedAt DESC`, `Id ASC`; Episode activity is not silently folded into this value |
| `RELEVANCE` | Epic 10B with search | deterministic tiers: exact title, title prefix, title contains, creator, normalized Tag, active Category, synopsis; then `UpdatedAt DESC`, `Id DESC` |
| `POPULAR` | Deferred | requires defined windows and trustworthy bookmark count, unique readers, completed reads, and/or views. Bookmark count alone must not be labeled popularity |
| `TRENDING` | Deferred | requires timestamped engagement events, abuse controls, a recent window, weighted event types, and explicit time decay |
| recommendation | Deferred | requires eligible candidate generation plus privacy-reviewed user/content features; it is not a `sort` alias |

## 6. Search design

### 6.1 Phase 1: deterministic basic search

Use parameterized PostgreSQL relational predicates over:

- Story title (highest priority);
- creator display name and slug;
- tag name/slug and category name/slug;
- Story synopsis (lowest priority).

Normalize the query with Unicode normalization and trimming in the application.
Use escaped `ILIKE`/`lower(...)` predicates for deterministic substring or
prefix matching. Do not concatenate raw user text into SQL. Enforce the query
length limit before database execution.

For Thai, substring matching is useful for exact character sequences and does
not require word segmentation. It will not understand word boundaries,
alternate spellings, omitted spaces, morphology, or semantic similarity.
Phase 1 must describe itself as basic character-sequence search.

### 6.2 Phase 2: measured fuzzy/prefix support

Enable `pg_trgm` only after Epic 10B captures representative query plans and a
larger fixture. Add a justified GIN/GiST trigram index over a canonical
normalized search expression or generated `search_text` column. Trigrams are
language-agnostic and can improve substring/fuzzy candidate retrieval for Thai,
but they still do not perform Thai word segmentation.

`unaccent` can improve Latin-script accent matching. It is not a Thai tokenizer
and must not be presented as one.

PostgreSQL full-text search with built-in configurations is useful for supported
space-delimited languages. The built-in `simple` configuration tokenizes on
boundaries and does not provide high-quality Thai segmentation. A generated
`tsvector` should therefore not be the primary Thai search design unless a
verified Thai tokenizer/dictionary is introduced and tested.

### 6.3 Phase 3: optional external search

Adopt an external engine only after measured needs such as Thai tokenization,
typo tolerance, faceting/ranking complexity, corpus size, or search latency
exceed the PostgreSQL design. Feed it through a transactional outbox and an
idempotent versioned indexer. PostgreSQL remains authoritative; search results
must be rechecked or rapidly tombstoned for moderation and visibility changes.

## 7. Query and index strategy

### 7.1 Epic 10B query shape

Keep the two-stage page operation:

1. apply the authoritative public eligibility predicate and filters;
2. count the filtered Story IDs for `PagedResponse`;
3. order and page Story IDs deterministically;
4. project only those IDs with creator, cover, taxonomy, and Episode aggregates.

This prevents collection joins from changing count or pagination cardinality.
Keep a bounded query count and verify generated SQL; do not materialize all
candidate Stories in application memory.

### 7.2 Candidate indexes

Create indexes only after `EXPLAIN (ANALYZE, BUFFERS)` on a representative
fixture demonstrates use. Initial candidates are:

```sql
-- LATEST public list and keyset-ready order
CREATE INDEX ix_stories_public_latest
ON stories (published_at DESC, updated_at DESC, id ASC)
WHERE status = 'Published'
  AND visibility = 'Public'
  AND deleted_at IS NULL;

-- UPDATED public list
CREATE INDEX ix_stories_public_updated
ON stories (updated_at DESC, published_at DESC, id ASC)
WHERE status = 'Published'
  AND visibility = 'Public'
  AND deleted_at IS NULL;

-- Latest public Episode metadata per Story
CREATE INDEX ix_episodes_public_story_published
ON episodes (story_id, published_at DESC, id ASC)
INCLUDE (slug)
WHERE status = 'Published'
  AND visibility = 'Public'
  AND deleted_at IS NULL;
```

The current Story index may remain during rollout and should be removed only
after plan comparison proves it redundant. PostgreSQL enum strings must match
the actual persisted casing generated by EF.

Do not add standalone indexes for low-cardinality `story_type`,
`language_code`, or `content_rating` automatically. The planner may prefer the
public ordering index plus filtering. If telemetry shows frequent selective
combinations, add a filter-first/order-second composite index for that measured
pattern. Avoid the combinatorial index explosion of every filter permutation.

Existing join indexes are suitable: Category/Tag slug resolves to its ID, the
reverse join index finds Story IDs, and the join primary key supports Story
projection. Creator slug is unique and `stories(creator_user_id, status)`
supports creator filtering; plan evidence should precede another creator
index.

Phase 2 may add one trigram index. Do not add both trigram and full-text indexes
without separate measured query requirements.

## 8. Pagination

Retain offset pagination and the current `PagedResponse` in Epic 10B for
backward compatibility and because the verified corpus is small. Ordering must
always include the unique Story ID tie-breaker.

Offset pagination is deterministic within a database snapshot but not a frozen
feed: if a Story is published between page requests, rows can shift, producing
a duplicate or omission across pages. Document that behavior; do not imply
snapshot consistency across independent HTTP requests.

Migrate when deep-page latency, large offsets, or feed churn becomes material.
The migration should be additive:

- keep `page`/`pageSize` for existing clients;
- add a mutually exclusive, opaque, versioned `cursor`;
- encode sort values plus the last Story ID and a hash/version of filter
  dimensions;
- reject a cursor used with different filters or sort;
- omit exact totals or document their extra cost for cursor mode.

Keyset comparison must mirror each sort direction exactly. Do not expose raw
timestamps as a client-constructed cursor.

## 9. Update and consistency strategy

Direct relational projection has no secondary discovery write. Source
mutations commit in their existing transaction and the next query observes
them under PostgreSQL statement semantics.

| Change | Discovery effect |
|---|---|
| Story created/updated while DRAFT | Not listed; direct detail remains concealed |
| Story published | Immediately eligible if PUBLIC; UNLISTED remains direct-only |
| Story archived/restored/deleted | Immediately removed; restored remains DRAFT until republished |
| visibility changed | PUBLIC enters list; UNLISTED leaves list in the same Story transaction |
| cover changed | next read resolves the new active cover |
| category/tag changed | next read uses committed joins |
| Episode published | count/latest Episode metadata changes immediately |
| Episode archived/deleted | count/latest Episode metadata recalculates immediately |
| creator display name changed | next read reflects it |
| creator slug changed | current domain prevents change after published Stories; before that, next read reflects it |
| media deleted/replaced | `CoverUrl` becomes null or resolves the new cover according to authoritative media status |

There are no asynchronous retries, stale-age thresholds, or projection
rebuilds in the selected design. Transaction rollback is the failure recovery:
an authoritative write either commits or does not. Query failures return the
shared safe 500 Problem Details and are not served from an unverified stale
copy.

If an asynchronous projection is introduced later:

- publish source changes through a transactional outbox in the same transaction;
- consume idempotently by `(aggregate_id, source_version/event_id)`;
- retry transient failures with bounded backoff and a dead-letter/quarantine
  path;
- rebuild from authoritative tables into a versioned shadow projection and
  atomically switch;
- remove/tombstone public-ineligible content with priority;
- monitor lag and expose no result older than the agreed moderation SLA.

## 10. Cache boundaries

No runtime cache is introduced in Epic 10A. Epic 10B should first measure
database and serialization time.

Safe future cache candidates are anonymous, PUBLIC discovery responses and
active Category taxonomy. A discovery cache key must include:

```text
contract version, normalized q, page/cursor, pageSize, storyType,
category, tag, creator, language, content rating, sort
```

Short-lived `Cache-Control: public, max-age=<small>, stale-while-revalidate=<small>`
is possible only after defining the concealment SLA. An ETag can hash the
normalized request plus response representation/version. `Last-Modified` can
use the maximum relevant source timestamp only if Episode, taxonomy, creator,
cover, moderation, and deletion changes are all represented; Story
`UpdatedAt` alone is insufficient.

Library, bookmark state, and Continue Reading are authenticated, user-specific,
and must be `private`/`no-store` as appropriate. They must never share the
anonymous discovery cache, even when rendered on Home. The frontend must keep
personal-section failure isolated from public discovery.

A future CDN can cache anonymous API responses/media by the same dimensions. A
future Redis layer belongs behind the query/cache abstraction and needs event-
driven invalidation for every lifecycle row listed above. Redis must not become
the authority for visibility.

## 11. Failure behavior

- Invalid parameters: 400 shared validation Problem Details with field errors.
- Empty valid result: 200 with an empty `PagedResponse`.
- Unsupported ranking: 400; never silently fall back to LATEST.
- Missing/inactive taxonomy filter: empty list, not resource disclosure.
- Database/query failure: safe 500 Problem Details; no partial fabricated page.
- Cover missing/inactive: Story remains discoverable with null `CoverUrl`.
- Aggregate subquery finds no public Episode: count 0 and nullable latest fields.
- Cancellation: propagate the request cancellation token across count and page
  queries.

## 12. Observability

Use existing application logging/telemetry facilities; do not add a monitoring
stack for Epic 10B.

Record structured, low-cardinality measurements:

- total query duration and separately count/page duration where practical;
- result count and page size;
- presence (not raw value) of `q`;
- sort and enum filter values;
- booleans for category/tag/creator filters;
- database timeout/cancellation/error classification;
- a configurable slow-query warning threshold, initially proposed at 250 ms
  pending local/CI baselines.

Do not log access/refresh tokens, user-private reader state, or raw search text.
Search text can contain sensitive information; collect only length buckets or a
one-way sampled fingerprint if a reviewed privacy policy later permits it.

Projection rebuild failures and stale age are not applicable to the selected
design. If a projection is later adopted, they become mandatory metrics.

## 13. Epic 10B implementation test plan

### Backend integration and contract

- PUBLIC/PUBLISHED appears; UNLISTED, DRAFT, ARCHIVED, DELETED, and soft-deleted
  do not appear.
- Direct UNLISTED detail remains compatible.
- Every filter alone and justified combinations: Story type, Category, Tag,
  creator, language, content rating.
- Query validation, whitespace `q`, maximum length, wildcard escaping, enum
  binding, unsupported sorts, and RELEVANCE-without-query behavior.
- Exact/prefix/substring behavior for English and Thai character sequences;
  explicit tests documenting Thai segmentation limitations.
- LATEST, UPDATED, and RELEVANCE deterministic order including equal timestamps
  and scores.
- Offset page boundaries and concurrent-insert behavior are documented/tested.
- Existing `PagedResponse` and `PublicStoryResponse` fields remain compatible.
- Latest Episode fields/count update on publish, archive, restore, and delete.
- Story visibility, taxonomy, cover, and creator profile updates are reflected
  without a rebuild.
- Missing/inactive media safely produces null cover.
- generated SQL uses a bounded query count and has no per-row N+1.
- representative-scale `EXPLAIN` assertions/benchmarks are diagnostic, not
  brittle exact-plan tests; record query duration budget separately.
- migration tests cover only indexes/extensions actually introduced.
- OpenAPI contains parameters, enum values, defaults, maximums, nullable
  additive fields, and anonymous security behavior.

### Frontend and browser

- typed serialization includes every filter and omits absent parameters;
- URL state is deterministic and back/forward/shareable;
- loading, empty, validation, network, retry, and stale-response suppression;
- search and filter changes reset pagination;
- LATEST/UPDATED/RELEVANCE availability follows the API contract;
- Story cards and current routes remain compatible;
- anonymous discovery remains isolated from authenticated Continue Reading;
- browser E2E covers search, combined filters, pagination, no mock fallback,
  Story Detail, all reader routes, and existing creator workflows.

## 14. Rollout and future migration

Epic 10B should:

1. add additive request/response contracts;
2. extend the existing direct query;
3. create only plan-justified indexes in an additive migration;
4. seed a representative test fixture and capture query plans;
5. update the existing frontend and browser workflow;
6. retain the query interface as the implementation boundary.

If measured PostgreSQL limits emerge, introduce an asynchronous read model
behind the same application response contract. Backfill and shadow-read compare
before switching. An external engine must be a candidate generator, while
PostgreSQL continues to enforce final public eligibility during migration.

## 15. Open architecture questions

These require later product/data decisions:

1. What event constitutes a view, unique reader, completion, and valid
   engagement for Popular/Trending?
2. What moderation concealment SLA would any future cache or asynchronous
   projection need to satisfy?
3. Which Thai search quality targets justify a tokenizer or external engine?
