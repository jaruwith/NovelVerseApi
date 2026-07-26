# Epic 9A — Public Discovery and Story Detail

## Architecture

Public discovery extends the existing Story and Episode query contracts. It does
not introduce a separate catalogue aggregate or duplicate publication rules.
Story remains the source of StoryType, visibility, taxonomy, creator, cover, and
publication state; Episode remains the source of the published reading order.

The frontend uses the same typed API client as creator authoring, but public
requests do not require a token. Home, Story Detail, and each reader consume only
public DTOs. The shared `resolvePublicEpisodeHref` function is the single mapping
from StoryType to reader route.

No database migration was required. Existing indexes on Story publication and
visibility and on Episode story/status/visibility/order cover these queries.

## Public API

- `GET /api/v1/stories`
  - `page` and `pageSize`
  - optional `storyType`
  - optional `categorySlug`
  - `sort=LATEST|UPDATED`
- `GET /api/v1/stories/{creatorSlug}/{storySlug}`
- `GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes`
- `GET /api/v1/categories`

The discovery response projects card-ready creator display name, synopsis,
StoryType, reading mode, content rating, taxonomy, nullable cover URL,
publication/update timestamps, and published Episode count. The detail contract
uses the same safe public projection. It never includes owner user IDs or
private profile fields.

## Visibility rules

Discovery contains only non-deleted, `PUBLISHED`, `PUBLIC` Stories. `DRAFT`,
`ARCHIVED`, `DELETED`, and `UNLISTED` Stories are excluded.

A published `UNLISTED` Story remains available by its opaque direct creator/story
slug URL. Its published public Episodes can also be listed and read. Draft,
archived, deleted, or missing direct URLs return the standard 404 Problem
Details response. Episode lists contain only non-deleted, `PUBLISHED`, `PUBLIC`
Episodes.

## Sorting, filtering, and query behavior

`LATEST` sorts by published time descending, then updated time descending, then
ID. `UPDATED` sorts by updated time descending, then published time descending,
then ID. The final ID tie-break makes paging deterministic.

StoryType and category filters execute in PostgreSQL. Public DTOs are projected
with `AsNoTracking`; categories, tags, creator profile, cover status, and Episode
count are composed into the query without per-card API calls or client-side N+1
requests. Categories return active rows in configured sort order.

## Frontend routes

- `/` — API-backed latest Story discovery with StoryType/category filters,
  loading, retry, empty state, and pagination.
- `/stories/{creatorSlug}/{storySlug}` — safe public metadata and published
  Episode list.
- `/read-novel/{creatorSlug}/{storySlug}/{episodeSlug}` — public Novel content.
- `/read-comic/{creatorSlug}/{storySlug}/{episodeSlug}` — public Comic pages.
- `/watch-video/{creatorSlug}/{storySlug}/{episodeSlug}` — public Video embed.

The creator-authenticated Novel preview remains available for authoring. Epic 9A
adds the explicitly public `read-novel` name rather than exposing that preview
route anonymously.

## Tests and E2E

PostgreSQL integration tests cover publication/visibility exclusion, direct
UNLISTED access, StoryType/category filtering, both sort modes, deterministic
paging, safe card metadata, cover URL mapping, Episode visibility/order,
categories, and OpenAPI route discovery.

Frontend tests cover anonymous API construction, loading, filtering, empty
state, retry, cards, Story Detail, Episode states, and all three route mappings.
The local Playwright workflow creates and publishes NOVEL, COMIC, and VIDEO
content, loads Home anonymously, verifies filters and absence of mock content,
opens each Story Detail, and follows each generated reader route.

## Known limitations and deferred reader features

- Discovery has no full-text search, ranking, popularity, recommendations, or
  personalization.
- Episode lists use a single functional page in the frontend; very large Story
  episode pagination is deferred.
- Covers have a neutral placeholder; there are no transformations or responsive
  renditions.
- The Novel route naming differs from the older creator `preview` terminology.
- Library, bookmarks, history, comments, ratings, Reader polish, accessibility
  refinement, and performance optimizations remain later Epics.
