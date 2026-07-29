# ADR: Discovery Projection Strategy

- Status: Proposed
- Date: 2026-07-28
- Epic: 10A — Discovery Architecture Design
- Decision: Direct relational query projection for Epic 10B

## Context

NovelVerse discovery currently projects public Story cards directly from
normalized PostgreSQL tables. It supports PUBLIC/PUBLISHED eligibility,
LATEST/UPDATED sorting, Story type, Category, Tag, language and content-rating
filters, deterministic offset pagination, creator metadata, cover URL,
taxonomy, and published Episode count.

Future discovery must support basic text search and richer metadata, and later
may support Popular, Trending, Recommendations, analytics-driven ranking,
moderation, and external indexing. The architecture must not add operational
systems or duplicated state before measured need.

The verified development corpus is 72 Stories and 66 Episodes. A representative
current latest query executed in approximately 0.05 ms locally. Existing
integration coverage uses small relational fixtures, so Epic 10B must add
representative-scale measurements before final index choices.

## Decision drivers

- immediate removal of archived, deleted, non-public, or moderated content;
- PostgreSQL remains the source of truth;
- current local/project scale and team operational capacity;
- backward compatibility of `GET /api/v1/stories`;
- deterministic filter/sort/pagination behavior;
- Thai search limitations must be explicit;
- a clean migration path to a read model or external search engine;
- no fake engagement scores or unused schema.

## Options considered

### Direct relational projection

Provides transactional freshness with no secondary write path. PostgreSQL can
support current filters, bounded aggregates, basic search, and measured indexes.
Complex ranking can eventually make queries expensive, but the application
query interface isolates that future change.

### PostgreSQL view

Centralizes SQL but does not cache or independently index results. It adds
schema/versioning ceremony without solving a demonstrated problem.

### PostgreSQL materialized view

Supports indexed aggregate reads but is stale between refreshes. Refresh
failure or lag can leave lifecycle-ineligible content visible, which is a poor
default for public visibility and future moderation.

### Synchronous projection table

Can be transactionally consistent but couples Story, Episode, Category, Tag,
creator profile, and media writes to duplicated discovery state. Projection
failure would block authoritative writes or create drift.

### Asynchronous projection table

Provides scalable, rebuildable reads, but requires a transactional outbox,
idempotent consumers, retries, backfill, lag monitoring, versioning, and a
strict visibility-removal SLA. This is the preferred database read-model option
if measured scale later requires denormalization.

### External search engine

Offers the best path for advanced Thai analysis, fuzzy matching, relevance,
faceting, and scale. It also introduces a cluster, index mappings, reindexing,
eventual consistency, and local-development burden. No current measurement
justifies it.

## Decision

Epic 10B will extend the existing direct relational query projection.

- The discovery document is an application/API DTO, not a persisted table.
- PostgreSQL normalized tables remain the only authority.
- Eligibility is evaluated at read time.
- Latest Episode metadata and count are derived with deterministic subqueries.
- Search is staged: safe deterministic substring matching first, measured
  trigram support second, optional external search third.
- LATEST and UPDATED remain supported. RELEVANCE is introduced only with a
  non-empty search query. POPULAR and TRENDING remain unsupported until
  authoritative engagement data exists.
- Offset pagination and `PagedResponse` remain for compatibility. Cursor
  pagination is an additive future migration.
- Epic 10B adds only indexes justified by representative `EXPLAIN` evidence.
- Discovery requires a PUBLISHED/PUBLIC/non-deleted Story and at least one
  PUBLISHED/PUBLIC/non-deleted Episode; UNLISTED remains direct-only.
- Story `updated_at` is canonical for UPDATED, and Episode publish/archive/
  restore/delete touches it transactionally.
- Inactive Categories are omitted from public taxonomy/filter output without
  disqualifying the Story; Tag filters use normalized text.
- RELEVANCE uses deterministic semantic tiers followed by
  `updated_at DESC, id DESC`.
- Raw search terms are not logged, and unsupported sorts return 400 Problem
  Details without fallback.

## Consequences

### Positive

- visibility and lifecycle changes are immediately consistent;
- no duplicated data, refresh process, backfill, or stale-projection failure;
- simplest local development and deployment;
- current API and frontend evolve additively;
- one query interface remains a seam for later replacement;
- no new infrastructure is required for basic search.

### Negative

- count plus page projection can become expensive at large scale;
- category/tag collections and Episode aggregates require multiple bounded SQL
  queries/subqueries;
- offset pages can shift when new Stories are published;
- PostgreSQL built-in full-text search does not provide high-quality Thai word
  segmentation;
- advanced ranking will require an engagement model and probably a later read
  model.

## Guardrails

- Do not create `discovery_projection`, materialized views, fake score columns,
  or external search dependencies in Epic 10B.
- Do not log raw search text or user-private reader state.
- Do not weaken the public eligibility predicate for search.
- Do not silently map unsupported sorts to LATEST.
- Do not add indexes for every filter permutation.
- Do not rename current response fields; additive nullable fields only.

## Revisit triggers

Reconsider an asynchronous projection table or external engine when one or more
are demonstrated:

- p95 discovery database time exceeds the agreed budget after justified
  indexing and query tuning;
- deep offset pagination is a material workload;
- aggregate/ranking queries create unacceptable write/read contention;
- corpus/search volume makes trigram or relational search impractical;
- product requires high-quality Thai tokenization, typo tolerance, facets, or
  semantic relevance;
- independent discovery availability/scaling is required;
- engagement and moderation event models are authoritative enough to feed a
  versioned projection.

## Migration path

Keep the public DTO and application query contract stable. Introduce a
transactional outbox, versioned idempotent projector, shadow projection/index,
and backfill. Compare shadow results with direct relational results, prioritize
visibility tombstones, then switch the query implementation. PostgreSQL remains
authoritative throughout.
