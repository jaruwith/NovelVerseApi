# Epic 7 — Comic Authoring Foundation

## Architecture

Comic authoring reuses Identity, creator-owned Story and Episode, JWT
authorization, Problem Details, MediaAsset upload/storage, the Story unit of
work, PostgreSQL, and the existing replace-all content philosophy. It adds a
dedicated `ComicPage` child collection rather than overloading NOVEL content
blocks.

## Domain

`ComicPage` contains `Id`, `EpisodeId`, one-based `SortOrder`, `MediaAssetId`,
`CreatedAt`, and `UpdatedAt`. Pages cascade with their Episode; media deletion
is restrictive and the MediaAsset deletion guard includes ComicPage references.
Application validation permits pages only on COMIC stories. NOVEL content
continues to reject non-NOVEL stories. COMIC episode publication requires at
least one persisted page.

## Workflow

The creator creates a COMIC Story and DRAFT Episode, uploads JPEG/PNG/WebP assets
with purpose `COMIC_PAGE`, adds them as pages, reorders or removes pages locally,
and saves the complete ordered list. Reload returns the persisted order.
Publishing the Story and Episode makes the ordered page response public.

## API

- `GET /api/v1/creator/stories/{storyId}/episodes/{episodeId}/comic-pages`
- `PUT /api/v1/creator/stories/{storyId}/episodes/{episodeId}/comic-pages`
- `GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/comic-pages`

The PUT body is `{ "pages": [{ "mediaAssetId": "..." }] }`. Array order is the
authoritative page order. Responses contain safe media URL, width, height, and
verified MIME metadata.

## Validation and authorization

Creator routes require an ACTIVE authenticated creator with a completed profile.
Story/Episode ownership is concealed as 404. Every page asset must exist, be
ACTIVE, belong to the creator, and have purpose `COMIC_PAGE`. Empty IDs,
duplicates, deleted assets, NOVEL_CONTENT, cover/avatar/thumbnail assets, and
other owners' assets are rejected. A COMIC episode cannot contain NOVEL blocks.

## Frontend

The existing creator flow can create COMIC stories. The Episode editor routes by
the backend StoryType. The functional Comic editor supports native page upload,
move up/down, delete, replace-all save, reload, and publish. The minimal public
route `/comic/{creatorSlug}/{storySlug}/{episodeSlug}` renders the returned
images vertically without reader polish.

## Migration and tests

Migration `20260726070345_ComicAuthoringFoundation` creates `comic_pages`, a unique
`(episode_id, sort_order)` index, a media lookup index, and restrictive
MediaAsset FK. PostgreSQL integration tests cover creation, media-purpose
validation, replace, reorder, delete, reload, publication, and public pages.
Frontend tests cover the native picker and exact API payload. Browser E2E covers
the complete real authoring and reader workflow while preserving the NOVEL
workflow.

## Known limitations

There is no drag-and-drop, bulk upload, captions, per-page soft delete, zoom,
gestures, preloading, lazy-render optimization, transitions, thumbnails,
transformations, moderation, or production CDN. Reader navigation and visual
polish remain future work.
