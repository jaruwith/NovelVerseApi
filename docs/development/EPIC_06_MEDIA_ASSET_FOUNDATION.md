# Epic 6 — Media Asset Foundation

## Architecture and domain

`MediaAsset` is an owner-scoped reusable aggregate with purpose, provider, opaque
storage key, sanitized original-name metadata, verified MIME/extension, byte and
pixel dimensions, SHA-256, lifecycle status, and timestamps. Enums persist as
stable strings. Purposes are `NOVEL_CONTENT`, `STORY_COVER`, `USER_AVATAR`,
`COMIC_PAGE`, and `VIDEO_THUMBNAIL`; the only provider is currently `LOCAL`.
Duplicate uploads deterministically create separate records. There is no
cross-owner or global deduplication.

The application owns `IMediaStorage`, `IImageInspector`, service, query, and unit
of work contracts. Infrastructure implements local files, ImageSharp decoding,
EF queries, and persistence. A future R2/S3 implementation can replace
`IMediaStorage` and add a provider enum without changing the public MediaAsset
contract.

## Upload and validation

`POST /api/v1/media-assets` accepts authenticated multipart fields `file` and
`purpose`. The account must be `ACTIVE`; creator-profile completion is not
required because avatars and other future purposes are user-level assets.
JPEG, PNG, and WebP are fully decoded with ImageSharp 3.1.12. The decoded format
must be allowed and must agree with the declared multipart Content-Type.
Empty, corrupt, unsupported, SVG, spoofed, oversized, and over-dimension images
are rejected with Problem Details. The default limits are 10 MiB and
12000×12000 pixels. SHA-256 is calculated during bounded buffering. Storage is
written before persistence and removed if persistence fails.

Original filenames never form storage paths. Only `Path.GetFileName` metadata,
bounded to 255 characters, is retained. Keys are generated as
`yyyy/MM/<guid>.ext`; `LocalMediaStorage` rejects rooted paths and any resolution
outside its configured root and uses create-new semantics.

## Access, ownership, and deletion

Active content is intentionally public at an opaque GUID URL for this foundation
sprint. Visibility/moderation may tighten this later. Metadata and delete routes
require JWT authentication and conceal non-ownership as 404. Responses never
expose physical paths. Content returns the verified MIME type, supports range
processing, sets `X-Content-Type-Options: nosniff`, and uses a one-day public
cache policy.

Owner deletion is a soft database lifecycle transition plus physical local-file
removal. It is idempotent for an already-owned deleted record. Deletion is
rejected with 409 while referenced by episode blocks, story covers, or avatars.
The episode-block FK is restrictive; content blocks never cascade from media.

## Novel IMAGE integration

Replace-content requires every IMAGE ID to resolve to an `ACTIVE`,
owner-matching `NOVEL_CONTENT` asset. Missing, deleted, wrong-purpose, and
cross-owner assets are validation failures. Creator and public content responses
include `mediaUrl`, `width`, `height`, and `mimeType`; TEXT and DIVIDER contracts
are unchanged.

## Routes

- `POST /api/v1/media-assets` — authenticated upload
- `GET /api/v1/media-assets/{id}` — owner metadata
- `DELETE /api/v1/media-assets/{id}` — owner deletion
- `GET /api/v1/media-assets/{id}/content` — public active bytes

All routes are controller-discovered in OpenAPI/Scalar.

## Configuration and local operation

`MediaStorage` in `appsettings.json` contains `Provider`, `LocalRoot`,
`MaxFileSizeBytes`, `MaxWidth`, `MaxHeight`, and `AllowedMimeTypes`. The default
relative root resolves below the API content root at
`NovelVerse.Api/App_Data/media` and is ignored by Git. Do not put secrets there.

Start PostgreSQL/Docker and use the existing documented local vertical-slice
workflow. Apply migrations with:

```powershell
dotnet ef database update --project NovelVerse.Infrastructure --startup-project NovelVerse.Api
dotnet run --project NovelVerse.Api
```

Run validation with:

```powershell
dotnet restore
dotnet build NovelVerseApi.slnx --configuration Release
dotnet test NovelVerseApi.slnx --configuration Release
dotnet list NovelVerseApi.slnx package --vulnerable --include-transitive
```

To clear development media, stop the API, verify the resolved target is exactly
`NovelVerse.Api/App_Data/media`, then delete only that directory. Database media
rows should also be cleared in a disposable development database; never use this
procedure for production.

Migration: `20260726060222_MediaAssetFoundation`.

## Tests and limitations

Integration tests generate tiny JPEG/PNG/WebP files in memory and cover decoder
metadata, SHA-256, storage keys, limits, authentication, concealment, public
delivery, deletion, and OpenAPI. Existing PostgreSQL/Testcontainers workflows
exercise migrations and relational behavior when Docker is available.

There are no transformations, renditions, CDN, R2/S3, moderation, or virus
scanning in this sprint. EXIF is neither rewritten nor exposed; production
storage processing should add malware scanning, moderation, quarantine,
visibility policy, and optional metadata stripping before broad deployment.
