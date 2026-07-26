# Epic 8 — Video Foundation

## Architecture

VIDEO is a third Episode content model alongside NOVEL content blocks and COMIC
pages. `VideoContent` is metadata only: NovelVerse persists a provider-neutral
reference while YouTube remains the source of truth for playback and thumbnail
bytes. The implementation follows the existing Domain → Application →
Infrastructure → API boundaries and uses the established story ownership,
creator prerequisites, transaction, Problem Details, versioned routing, smoke,
and browser workflows.

An Episode has at most one `VideoContent`. Only a VIDEO Story Episode can use
the contract. VIDEO publication requires saved video content. The Application
layer also rejects a VIDEO Episode containing Novel blocks or Comic pages.
Existing Novel and Comic services independently enforce their StoryType.

## Domain and persistence

`VideoContent` stores `Id`, `EpisodeId`, `Provider`, `VideoId`, `OriginalUrl`,
nullable `Title`, `ThumbnailUrl`, nullable `DurationSeconds`, `CreatedAt`, and
`UpdatedAt`. `VideoProvider.YouTube` is persisted as a stable enum string. A
unique Episode foreign key enforces one-to-one ownership; Episode deletion
cascades to its content. Provider plus VideoId is indexed for lookup without
imposing global deduplication.

Migration: `20260726074021_VideoFoundation`.

## Validation

Supported HTTPS URL forms are:

- `https://youtu.be/{11-character-video-id}`
- `https://youtube.com/watch?v={11-character-video-id}`
- `https://www.youtube.com/watch?v={11-character-video-id}`

The backend parses the URI, checks the exact host and route, and permits only
the YouTube ID character set. It rejects HTTP, malformed/missing IDs, playlist,
channel, and Shorts routes. It does not call YouTube APIs. The canonical public
thumbnail reference is generated as
`https://i.ytimg.com/vi/{videoId}/hqdefault.jpg`; no thumbnail is downloaded.
Optional titles are limited to 200 characters.

## API

Authenticated creator routes:

- `GET /api/v1/creator/stories/{storyId}/episodes/{episodeId}/video-content`
- `PUT /api/v1/creator/stories/{storyId}/episodes/{episodeId}/video-content`

Public route for a published Story and Episode:

- `GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/video-content`

The PUT body is `{ "url": "...", "title": "..." }`. Replacing content is
atomic and returns the newly persisted safe DTO. Ownership concealment and
shared Problem Details behavior are unchanged.

## Frontend workflow

The creator can create a VIDEO Story and Episode, paste a supported YouTube URL,
see client-side format feedback, save, reload the backend-derived thumbnail and
Video ID, then publish. The client validation is only a usability layer. The
minimal public reader embeds the stored ID using `youtube-nocookie.com`, with
no autoplay.

## Provider expansion

Adding Vimeo later requires a new stable provider enum value and a provider
parser/URL builder selected by Application policy. The entity and public DTO
already separate provider, provider ID, original URL, and thumbnail URL, so no
uploaded-media or YouTube-specific database redesign is required.

## Known limitations

- YouTube metadata, availability, privacy, title, duration, and thumbnail
  existence are not verified because no YouTube API is called.
- Duration remains null in this foundation.
- Shorts, playlists, channels, alternate hosts, and non-HTTPS URLs are not
  supported.
- The reader is a functional iframe only: no autoplay, analytics, custom
  player, availability monitoring, or reader polish.
- Moderation and link-health processing remain future work.
