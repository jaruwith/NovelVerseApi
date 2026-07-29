# Epic 10B — Basic Search and Discovery Filters

## Implementation

Public discovery remains an EF Core direct relational projection over normalized PostgreSQL tables. `GET /api/v1/stories` accepts `q`, `page`, `pageSize`, `storyType`, `categorySlug`, `tag`, `creatorSlug`, `languageCode`, `contentRating`, and `sort`. Existing clients retain `LATEST` as the default without a query; a non-empty query defaults to `RELEVANCE`.

Eligible rows are non-deleted `PUBLISHED` + `PUBLIC` Stories with at least one non-deleted `PUBLISHED` + `PUBLIC` Episode. Published `UNLISTED` Stories remain available by direct detail URL. Inactive categories are omitted from public taxonomy and category matching, but an inactive relationship does not exclude an otherwise eligible Story.

## Search and relevance

Input is trimmed, repeated whitespace is collapsed, and matching is a parameterized PostgreSQL `ILIKE` character-sequence comparison. Search covers title, creator display name/slug, normalized tag, active category name/slug, then synopsis. It does not search Episode content or emit raw search terms to logs.

Relevance uses deterministic tiers: exact title, title prefix, title contains, creator display name or slug, normalized tag, active category name or slug, and synopsis contains. Ties use `Story.updated_at DESC, Story.id DESC`. Thai behavior is deliberately literal character-sequence matching; PostgreSQL does not provide Thai word segmentation in this phase.

## Filters and errors

Filters combine with `AND`; searchable fields combine with `OR`. Tag is a trimmed, case-insensitive normalized textual value. Unknown or inactive category slugs produce an empty page. Invalid enums, malformed pagination, unsupported sorts, and `RELEVANCE` without `q` return HTTP 400 Problem Details. `POPULAR` and `TRENDING` are unsupported.

## Updated semantics and Episode metadata

`Story.updated_at` is canonical for `UPDATED`. Story metadata and Story lifecycle operations already update it. Episode publish, archive, restore, and delete now touch the owning Story in the same transaction. Reader progress and bookmarks do not.

Discovery summaries add nullable latest published public Episode ID, slug, title, and publication timestamp plus the existing published Episode count. Selection orders by Episode publication time then Episode ID, both descending, and is projected without frontend follow-up requests.

## Query plan and indexes

The approved Epic 10A local measurement contained 72 Stories and returned the relational discovery query in approximately 0.05 ms. Epic 10B adds no migration or PostgreSQL extension: that scale does not justify speculative index write cost. Existing primary, foreign-key, taxonomy join, and lifecycle indexes remain sufficient.

Production-like growth should trigger `EXPLAIN (ANALYZE, BUFFERS)` review. Initial candidates are partial `(published_at DESC, id DESC)` and `(updated_at DESC, id DESC)` Story indexes, followed by an Episode lifecycle/order index. `pg_trgm` should be adopted only after measured contains-search latency warrants it.

Offset pagination remains compatible with `PagedResponse`; every sort has an ID tie-breaker. A future additive cursor can encode `(rank, updated_at, id)`, `(updated_at, id)`, or `(published_at, id)`.

## Tests and limitations

Integration coverage includes eligibility/direct access, filters, normalized English and Thai matching, relevance tiers/ties, invalid sorts, latest Episode metadata, lifecycle timestamps, pagination, and OpenAPI. Frontend and browser validation cover URL restoration, request serialization, states, filters, metadata, real API use, all readers, and Library regressions.

Known limitations are literal substring matching, offset drift during concurrent publishing, and no popularity/trending/recommendation ranking. Migration toward `pg_trgm`, cursor pagination, or an external index remains evidence-driven and additive.
