# Sprint 3B — Novel Content Blocks

Sprint 3B gives NOVEL Episodes an ordered, structured content model. Content is stored as data rather than HTML or Markdown, so text and images can be safely interleaved.

## Block model

Each `EpisodeContentBlock` has an ID, Episode ID, block type, SortOrder, optional TextContent or future MediaAssetId, and timestamps.

- `TEXT` requires trimmed, non-empty plain text of at most 20,000 characters. MediaAssetId must be null. HTML-like tags and comments are rejected.
- `IMAGE` requires MediaAssetId and requires null TextContent. Media assets and upload/storage are future dependencies; the GUID is only a reference in this sprint.
- `DIVIDER` requires both payload fields to be null.

Blocks are supported only when the Episode belongs to a `NOVEL` Story.

## Replace and read endpoints

Authenticated creator endpoints:

- `PUT /api/v1/creator/stories/{storyId}/episodes/{episodeId}/content`
- `GET /api/v1/creator/stories/{storyId}/episodes/{episodeId}/content`

Anonymous direct-read endpoint:

- `GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/content`

Example replacement:

```json
{
  "blocks": [
    { "type": "TEXT", "textContent": "Chapter opening", "mediaAssetId": null },
    { "type": "IMAGE", "textContent": null, "mediaAssetId": "11111111-1111-1111-1111-111111111111" },
    { "type": "DIVIDER", "textContent": null, "mediaAssetId": null }
  ]
}
```

Array order atomically replaces the complete content and becomes SortOrder `1..N`. An empty array is valid for a draft Episode. A null array is invalid.

## Word count

WordCount is stored on Episode and recalculated from TEXT blocks after every replacement. The deterministic counter treats contiguous non-Thai letters/digits as one token. Thai has no reliable whitespace boundary, so each Thai Unicode letter is counted as one conservative token while combining marks are ignored.

This avoids counting an entire Thai paragraph as one word without adding an external tokenizer. It is an approximation and can overcount Thai words composed of several letters; it is not linguistic segmentation.

## Publication and public access

A NOVEL Episode requires at least one non-empty TEXT block before publication. IMAGE-only, DIVIDER-only, and empty content cannot publish. COMIC and VIDEO retain their temporary Sprint 3A publication behavior.

Public content requires both Story and Episode to be PUBLISHED. PUBLIC and UNLISTED Episodes are available by direct URL; draft, archived, or deleted Episodes return 404.

## Persistence and commands

Migration `NovelContentBlocks` creates `episode_content_blocks`, the unique `(episode_id, sort_order)` index, and `episodes.word_count` with default zero.

```powershell
dotnet tool restore
dotnet tool run dotnet-ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api
dotnet test NovelVerseApi.slnx
```

Comic pages, YouTube video content, upload/R2 storage, comments, reader progress, search, moderation, payments, and production OAuth are out of scope. Comic pages and validated YouTube embeds follow in later content sprints.
