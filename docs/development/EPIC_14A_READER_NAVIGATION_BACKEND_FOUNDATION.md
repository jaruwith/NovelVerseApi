# Epic 14A Reader Navigation Backend Foundation

## Scope and contract

Epic 14A adds one type-neutral, anonymous read endpoint for NOVEL, COMIC, and VIDEO readers:

`GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/navigation`

The response contains the Story (`id`, `title`, `creatorSlug`, `slug`, `storyType`), the current Episode (`id`, `title`, `slug`, `episodeNumber`, `sortOrder`, `visibility`), and nullable previous/next Episode summaries (`title`, `slug`, `episodeNumber`). It deliberately contains no URL, identity, ordinal, total, lifecycle reason, moderation reason, or Series/Season/Volume field. The controller returns a complete `200`, generic `404` Problem Details, or bounded `504` Problem Details. It sets `Cache-Control: no-store`; there is no navigation-specific limiter or cache.

## Eligibility and ordering

The projection resolves the Story through its current owner `UserProfile.creator_slug` and requires exact creator, Story, and Episode slug matches. The Story must be `Published`, not deleted, and moderation-visible. The current Episode must be `Published`, not deleted, moderation-visible, and either `Public` or `Unlisted`.

For a `Public` current Episode, adjacent candidates must also be `Published`, not deleted, moderation-visible, and `Public`. Draft, archived, deleted, hidden, and unlisted candidates are skipped. An `Unlisted` current Episode remains direct-only and returns both neighbors as null.

The authoritative tuple is `sort_order ASC, episode_number ASC, id ASC`. The existing unique filtered `(story_id, episode_number)` index means two non-deleted eligible Episodes cannot currently tie on both `sort_order` and `episode_number`; `id` remains the final deterministic SQL key for forward compatibility and deleted-row separation.

## Query, consistency, and timeout

`CreatorEpisodeNavigationReadStore` executes one fully parameterized PostgreSQL statement. A materialized current-Episode CTE and two lateral `LIMIT 1` seeks produce the complete projection within one statement snapshot. There is no entity graph loading, lazy loading, `Include`, window rank/count, N+1, fallback query, shared actor state, or caller-controlled SQL fragment.

The handler propagates the request cancellation token through EF Core/Npgsql. The named `reader-navigation` request-timeout policy is two seconds. A forced PostgreSQL lock proves cancellation returns `504 application/problem+json`, exposes no partial navigation object, and performs no fallback command.

Coordinated transaction tests cover reorder, hide, archive, delete, and PUBLIC-to-UNLISTED commits. A response may reflect either valid statement boundary; it cannot combine current and neighbor state from different SQL commands. A retry returns the latest committed truth.

## OpenAPI and security

Runtime OpenAPI proves the anonymous GET route, exact response schema, `200` JSON, and `404`/`504` Problem Details. It does not advertise a navigation-only `429`. No `UserId`, `CreatorId`, frontend href, ordinal, total, Analytics, Comments, or Series contract was added.

Exact owner/Story/Episode matching and current lifecycle predicates prevent cross-creator and cross-Story resolution. Generic not-found responses conceal draft, archived, deleted, and moderation-hidden states. Current unlisted metadata is returned only for its exact direct slug and never appears as neighbor metadata.

## PostgreSQL and index decision

The disposable target-scale fixture applies the migration chain from zero, seeds one 10,000-Episode Story and 990,000 unrelated Episodes, and mixes PUBLIC, UNLISTED, DRAFT, ARCHIVED, deleted, and hidden rows with ASCII and Unicode slugs.

The pre-index baseline met the 150 ms warm budget, but the last-Episode EXPLAIN selected the global `IX_episodes_sort_order`, took 96.509 ms, and read 23,532 shared blocks. A first broad composite experiment was not selected and was discarded with its disposable database. A partial covering candidate keyed by `(story_id, sort_order, episode_number, id) INCLUDE (title, slug)` for currently eligible PUBLIC rows reduced the last lookup to 0.158 ms and zero shared reads. This material boundary and buffer improvement justified the single index-only migration `20260801155124_AddReaderNavigationAdjacencyIndex`.

With the checked-in index, representative EXPLAIN results were:

| Lookup | Execution | Shared hit/read blocks | Episode plan |
| --- | ---: | ---: | --- |
| first | 0.141 ms | 13 / 0 | Story/slug index plus adjacency index-only seek |
| middle | 0.150 ms | 14 / 0 | Story/slug index plus adjacency index-only seeks |
| last | 0.097 ms | 13 / 0 | Story/slug index plus adjacency index-only seek |
| unlisted | 0.101 ms | 6 / 0 | exact current lookup; lateral seeks return no rows |
| missing | 0.081 ms | 5 / 0 | bounded exact lookup |

No Episode sequential scan, window scan, unbounded sort, row explosion, or unrelated-Episode scan remained. The index adds write/storage cost only for eligible PUBLIC rows and stores the two adjacent-summary strings. Existing indexes remain responsible for exact `(story_id, slug)` current resolution.

## Performance evidence

Seeding one million Episodes took 21.28 seconds in disposable PostgreSQL 16. Startup, migration, analysis, and seeding were excluded from measurements. Navigation remained exactly one SQL command per request and serialized to 466 bytes.

- cold combined: p50 11.84 ms, p95 26.85 ms, maximum 35.74 ms
- warm combined: p50 2.41 ms, p95 3.32 ms, maximum 18.43 ms
- first warm: p50 2.66 ms, p95 3.46 ms, maximum 18.43 ms
- middle warm: p50 2.57 ms, p95 3.17 ms, maximum 3.55 ms
- last warm: p50 2.21 ms, p95 2.61 ms, maximum 2.84 ms

The opt-in gate is `NOVELVERSE_RUN_READER_NAVIGATION_SCALE=1` on `ReaderNavigationPerformanceEvidenceTests`. Its PostgreSQL instance, generated data, and experimental indexes are disposable; it never reads the configured development connection.

## Automated and clean-database evidence

`ReaderNavigationIntegrationTests` covers all Story types, Unicode and ASCII slugs, exact matching, first/middle/last/single boundaries, tied sort order, ineligible-neighbor skipping, direct-only UNLISTED behavior, Story and current-Episode lifecycle concealment, cross-owner isolation, moderation restore, one-command counting after serialization, coordinated lifecycle races, timeout, no-store, and runtime OpenAPI.

`SocialCleanDatabaseReleaseTests` now applies all 13 migrations from an empty PostgreSQL 16 database, verifies none pending, starts the actual Release API DLL, performs five health checks and the API smoke, and proves first/middle/last navigation, UNLISTED direct-only behavior, generic 404 concealment, and no-store. Its API process and disposable database are removed in `finally`; the development database is not used by the proof.

## Reading History scope review

Existing reading progress remains one latest Episode per authenticated user per Story. `reading_progress` enforces unique `(user_id, story_id)`, and PUT updates that row to the latest Episode. Ownership is JWT-derived. `GET /api/v1/me/reading-progress` is paged (default 20), ordered by `last_accessed_at DESC, id ASC`, and omits progress whose current Story/Episode is unpublished, deleted, or moderation-hidden. Existing PostgreSQL integration tests cover authorization, user isolation, upsert replacement, ordering, pagination, and inaccessible-list omission.

Epic 14B closes the two approved Reader State consistency follow-ups. Both reading-progress GET responses now emit `Cache-Control: private, no-store`. The paged and per-Story projections share one eligibility predicate covering the persisted Episode/Story relationship, published state, deletion, and moderation visibility. An inaccessible saved target is omitted from the page and generically concealed by the per-Story lookup; neither query guesses a replacement Episode. Focused PostgreSQL tests prove cache directives, predicate parity across draft, archived, deleted, and hidden Story/Episode states, and existing User A/B isolation. No delete-one or clear-all mutation was added.

## Accepted limitations and remaining frontend work

- No ordinal or total is returned; readers can use nullable adjacency and the existing Episode list.
- UNLISTED Episodes expose no neighbors by design.
- Navigation consumes current lifecycle truth but has no dependency on future Publishing, scheduling, Series, Season, or Volume orchestration.
- The frontend Epic 14B implementation supplies the shared Reader Shell, Back to Story UX, previous/next controls, keyboard behavior, deep-link integration, paged History UI, identity clearing, and real-stack Browser E2E across NOVEL/COMIC/VIDEO.
- Comments, History deletion, scheduling, and Series are outside Epic 14A.
