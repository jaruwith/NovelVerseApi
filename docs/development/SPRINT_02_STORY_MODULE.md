# Sprint 2 — Story Module

## Objective

Authenticated ACTIVE users with a completed creator profile can create and manage stories. Public readers can browse published public stories and open published public or unlisted stories directly. Chapters are intentionally not part of this sprint.

## Domain model and persistence

- `Story`: creator, title, globally unique active slug, synopsis, language, status, visibility, content rating, optional cover reference, lifecycle timestamps.
- `Category`: seeded, ordered catalog with active/inactive state.
- `Tag`: reusable name with case/whitespace-normalized uniqueness.
- `StoryCategory` and `StoryTag`: composite-key many-to-many joins.

Tables are `stories`, `categories`, `story_categories`, `tags`, and `story_tags`. Keys are UUIDs, timestamps use `timestamptz`, and names use snake_case.

## Lifecycle and visibility

Transitions are `DRAFT -> PUBLISHED -> ARCHIVED -> DRAFT`. Delete is a soft transition to `DELETED`; deleted stories cannot be restored in Sprint 2. Publishing requires a synopsis and at least one active category. Publishing sets `published_at`, archiving sets `archived_at`, and deleting sets `deleted_at`.

`PUBLIC` published stories appear in listings and direct detail. `UNLISTED` published stories appear only at their direct creator/story slug URL. Draft, archived, and deleted stories never appear publicly.

## Creator prerequisites

Creator endpoints require a JWT. Mutations and creator reads require an ACTIVE user. Creation additionally requires nonblank `UserProfile.DisplayName` and `UserProfile.CreatorSlug`; this sprint does not generate creator slugs.

## Endpoints

- `POST /api/v1/creator/stories`
- `GET /api/v1/creator/stories`
- `GET /api/v1/creator/stories/{storyId}`
- `PUT /api/v1/creator/stories/{storyId}`
- `POST /api/v1/creator/stories/{storyId}/publish`
- `POST /api/v1/creator/stories/{storyId}/archive`
- `POST /api/v1/creator/stories/{storyId}/restore`
- `DELETE /api/v1/creator/stories/{storyId}`
- `GET /api/v1/stories`
- `GET /api/v1/stories/{creatorSlug}/{storySlug}`
- `GET /api/v1/categories`

Creator list supports `status`, `page`, and `pageSize`. Public list supports `categorySlug`, `tagSlug`, `languageCode`, `contentRating`, `sort` (`publishedAt` or `updatedAt`), `page`, and `pageSize`.

## Validation

- Title: required, 200 characters maximum.
- Synopsis: 5,000 characters maximum; required to publish.
- Languages: `th` (default) and `en`.
- Categories: zero to three in draft; at least one active category to publish; duplicate IDs rejected.
- Tags: zero to ten; each trimmed and limited to 50 characters; blank and normalized duplicates rejected.
- Pagination: page >= 1; page size 1–100.
- Slugs: lowercase Unicode letters/numbers in kebab-case, 200 characters maximum at persistence level.

## Slugs, categories, and tags

Missing story slugs are generated from the title. Punctuation is removed, separators collapse, and safe Thai Unicode is retained. Empty results are rejected. Generated collisions use `slug`, `slug-2`, `slug-3`; supplied collisions return 409. A filtered PostgreSQL unique index on non-deleted story slugs is the race-safe final guard. Slugs can change only in DRAFT.

The development catalog seeds fantasy, romance, action, mystery, horror, science-fiction, drama, comedy, slice-of-life, and other, with Thai display names. Tags normalize trimmed text using invariant lowercase and are reused across stories.

## Examples

Create:

```json
{
  "title": "เมืองลับแล",
  "synopsis": "การเดินทางสู่เมืองที่ไม่มีในแผนที่",
  "languageCode": "th",
  "visibility": "PUBLIC",
  "contentRating": "GENERAL",
  "categoryIds": ["20000000-0000-0000-0000-000000000001"],
  "tags": ["ผจญภัย", "เวทมนตร์"]
}
```

Update (category and tag collections replace the previous collections):

```json
{
  "title": "เมืองลับแล ฉบับแก้ไข",
  "slug": "เมืองลับแล",
  "synopsis": "เรื่องย่อฉบับแก้ไข",
  "languageCode": "th",
  "visibility": "UNLISTED",
  "contentRating": "TEEN",
  "coverMediaAssetId": null,
  "categoryIds": ["20000000-0000-0000-0000-000000000001"],
  "tags": ["ผจญภัย"]
}
```

## Commands

```powershell
dotnet ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api
dotnet test NovelVerseApi.slnx
dotnet run --project NovelVerse.Api
```

Create a future migration with:

```powershell
dotnet ef migrations add <MigrationName> --project NovelVerse.Infrastructure --startup-project NovelVerse.Api --output-dir Persistence/Migrations
```

## Out of scope and next sprint

No chapters, reader progress, comments, ratings, reviews, bookmarks, follows, payments, advertisements, moderation, search engine, media storage, or production social OAuth are included. The Chapter sprint can build chapter ownership, ordering, draft/publish behavior, and chapter content on the Story ownership and visibility rules established here.
