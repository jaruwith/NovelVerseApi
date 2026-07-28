# Epic 9B — Reader Library & Progress

## Architecture

Epic 9B adds authenticated personal reader state without changing anonymous public reading. It reuses JWT authentication, active-user validation, public Story/Episode lifecycle rules, `PagedResponse`, Problem Details, PostgreSQL, and the existing public reader route resolver.

`StoryBookmark` stores one bookmark per user and Story. `ReadingProgress` stores one current Episode per user and Story. No separate event-history table is created, so repeated reader loads update a bounded row rather than producing unbounded history.

## Data model

`story_bookmarks` contains `id`, `user_id`, `story_id`, and `created_at`. `(user_id, story_id)` is unique. User/Story lookups and newest-bookmark ordering are indexed.

`reading_progress` contains `id`, `user_id`, `story_id`, `episode_id`, `last_accessed_at`, `created_at`, and `updated_at`. `(user_id, story_id)` is unique, and `(user_id, last_accessed_at)` supports Continue Reading. User, Story, and Episode foreign keys use restrictive deletion.

Migration: `20260726094820_ReaderLibraryProgress`.

## API

All routes below require a valid JWT and derive the user ID from its authenticated claims:

- `POST /api/v1/me/library/stories/{storyId}` — idempotently bookmark an accessible published Story.
- `DELETE /api/v1/me/library/stories/{storyId}` — idempotently remove a bookmark.
- `GET /api/v1/me/library?page=&pageSize=` — newest bookmarks first.
- `PUT /api/v1/me/reading-progress` — upsert `{ storyId, episodeId }`.
- `GET /api/v1/me/reading-progress?page=&pageSize=` — most recently accessed Stories first.
- `GET /api/v1/me/reading-progress/{storyId}` — current resume target for one Story.

Responses contain public Story/Episode routing metadata and never contain a user ID.

## Visibility and privacy

Published PUBLIC and UNLISTED Stories can be bookmarked. UNLISTED follows the existing direct-access policy. Draft, archived, deleted, or missing Stories are concealed as not found. Progress accepts only a published Episode belonging to the supplied published Story. A mismatched Story/Episode pair is rejected as not found.

Queries always scope personal rows by the authenticated user. The API never accepts a user ID from the client. Personal endpoints require an ACTIVE account. Anonymous discovery and all existing public content endpoints remain unchanged.

## Reader integration

After NOVEL content, COMIC pages, or VIDEO metadata loads successfully, the authenticated frontend issues the progress upsert. Anonymous sessions do not issue it. A shared request guard coalesces duplicate in-flight calls and records each Episode only once per page session, including React Strict Mode remounts. Progress failure is intentionally non-blocking and does not hide already validated public content.

## Frontend behavior

`/library` is an authenticated functional page with Bookmarked Stories and Continue Reading. Anonymous access redirects to `/login?next=%2Flibrary`. Story Detail remains public and provides an add/remove bookmark control; anonymous intent redirects to login while preserving the Story Detail destination. Authenticated Home adds a bounded Continue Reading section whose failure cannot break public discovery.

Resume links use the Epic 9A `resolvePublicEpisodeHref` mapping for NOVEL, COMIC, and VIDEO.

## Tests

PostgreSQL/API coverage verifies authentication, bookmark idempotency/removal, lifecycle visibility, user isolation, progress upsert/replacement, invalid Episode rejection, Story/Episode mismatch, all StoryType resume projections, and required indexes. Frontend coverage verifies bookmark interaction, Library states/removal, anonymous redirect, authenticated Home personalization, route resolution, duplicate-write suppression, anonymous behavior, and non-blocking progress failures. The local browser vertical slice covers persistence against the real API.

## Known limitations

- Progress is Episode-level only.
- No Novel paragraph, Comic page, or Video timestamp position is stored.
- No historical event stream or retention policy exists because only current progress is needed.
- No offline state, synchronization, recommendations, ratings, comments, or social features are included.
- Progress writes are best-effort from the browser; no background retry queue is provided.

Future granular progress can add provider-specific position data behind a separate contract while retaining the current per-user/per-Story resume record.
