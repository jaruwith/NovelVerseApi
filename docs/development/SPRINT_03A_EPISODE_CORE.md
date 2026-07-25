# Sprint 3A — Story Type and Episode Core

Sprint 3A adds Story content metadata and the shared metadata-only Episode lifecycle.

## Story metadata

- `StoryType`: `NOVEL`, `COMIC`, `VIDEO`.
- `ReadingMode`: `VERTICAL`, `LEFT_TO_RIGHT`, `RIGHT_TO_LEFT`.
- New stories default to `NOVEL` and `VERTICAL`; migration `EpisodeCore` assigns those defaults to existing rows.
- `StoryType` is editable only until the first Episode is created, including when that Episode is later deleted. `ReadingMode` remains editable.
- Creator and public Story responses expose both fields.

## Episode lifecycle and ordering

Episodes default to `DRAFT` and `PUBLIC`. `DRAFT → PUBLISHED → ARCHIVED → DRAFT` is the supported path. Delete is a one-way soft delete to `DELETED`. Deleted Episodes cannot be edited or restored, and published slugs are immutable.

EpisodeNumber and SortOrder are positive and independent. Reorder accepts every non-deleted Episode ID exactly once, rejects duplicates/missing/foreign IDs, and atomically assigns SortOrder `1..N`. EpisodeNumber does not change.

Publishing metadata without content is intentionally allowed only in Sprint 3A. Sprint 3B adds Novel blocks, Sprint 3C adds Comic pages, and Sprint 3D adds validated YouTube embeds.

## Endpoints

Authenticated creator routes:

- `POST|GET /api/v1/creator/stories/{storyId}/episodes`
- `GET|PUT|DELETE /api/v1/creator/stories/{storyId}/episodes/{episodeId}`
- `POST .../{episodeId}/publish|archive|restore`
- `POST /api/v1/creator/stories/{storyId}/episodes/reorder`

Anonymous public routes:

- `GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes`
- `GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}`

Listings expose only published, public Episodes of a published Story. Direct URLs additionally expose published, unlisted Episodes. Ineligible resources return 404.

## Validation and commands

Title is required (200 maximum), slug is 200 maximum, synopsis is 2,000 maximum, and EpisodeNumber/SortOrder are at least 1. Slugs use Story Unicode-safe normalization and numeric collision suffixes. Filtered unique indexes enforce active `(story_id, slug)` and `(story_id, episode_number)` uniqueness.

```powershell
dotnet tool restore
dotnet tool run dotnet-ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api
dotnet test NovelVerseApi.slnx
```
