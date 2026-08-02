# Epic 14 Reader Navigation Architecture Evidence

Review date: 2026-08-02

This is the final independent backend and cross-stack architecture review for Epic 14. It follows `docs/ENGINEERING_RULES.md`. The original independent review found no backend blocker but withheld cross-stack approval for the frontend privacy/concurrency and Browser E2E blockers recorded in the frontend evidence. The blocker-closure validation below records that those issues were subsequently corrected without changing backend product code, navigation SQL, the API contract, or migrations.

## Review baseline

- Branch: `feature/series-publishing-architecture`
- Baseline HEAD: `16b23c6e73c3dce0e91ffb7681c83e9c165489b5`
- Baseline dirty inventory: 10 tracked modifications and 8 untracked Epic 14A files; no staged files
- Baseline `git diff --check`: pass
- Release API: rebuilt with 0 warnings and 0 errors, then started through `scripts/start-local-api.ps1`
- PostgreSQL: long-lived `novelverse-postgres`, PostgreSQL 16 image, accepting connections
- Migration state: 13 applied, 0 pending
- Navigation performance fixture hash: `9DC5580ED4964A5363774DBE556F08DB202BEBDF49565499EBA3E66BBBB23CCF`
- Epic 14A decision document hash: `95A3677B4B799FE8FE93DAA8F7A5A217F2206F8294EA0C74DB6D9F00CC977A3C`

## Architecture alignment

The implementation is additive and keeps the existing Clean Architecture boundaries:

- `EpisodesController` exposes a thin anonymous GET action and delegates to the application handler.
- `GetCreatorEpisodeNavigationQueryHandler` owns not-found translation and depends on the application-owned read-store interface.
- `CreatorEpisodeNavigationReadStore` owns the PostgreSQL projection.
- The response consists only of safe application DTOs; no EF entity is serialized.
- Dependency registration is scoped and follows existing Application/Infrastructure conventions.
- No Comments, Reader Settings, Series, Season, Volume, scheduled publishing, History deletion, ordinal, or total behavior was introduced.

The binding architecture decisions are satisfied: a dedicated endpoint, no frontend hrefs, no navigation-only limiter, PUBLIC-only adjacency, direct-only UNLISTED behavior, exactly one navigation statement, `no-store`, private Reader State reads, and latest-per-user-per-Story progress.

## Final API contract

`GET /api/v1/stories/{creatorSlug}/{storySlug}/episodes/{episodeSlug}/navigation`

Runtime serialization and runtime OpenAPI agree on these exact fields:

- `story`: `id`, `title`, `creatorSlug`, `slug`, `storyType`
- `currentEpisode`: `id`, `title`, `slug`, `episodeNumber`, `sortOrder`, `visibility`
- `previousEpisode`: nullable `title`, `slug`, `episodeNumber`
- `nextEpisode`: nullable `title`, `slug`, `episodeNumber`

Runtime media types are `application/json` for 200 and `application/problem+json` for 404 and 504. The operation has no security requirement and does not advertise 429. The contract contains no href, ordinal, total, sequence enum, identity field, moderation/lifecycle reason, or Series/Season/Volume field.

## Eligibility, concealment, and order

The single projection requires exact current-owner creator slug, exact Story slug, and exact Episode slug. The Story must be Published, non-deleted, and moderation-visible. The current Episode must be Published, non-deleted, moderation-visible, and PUBLIC or UNLISTED.

Only Published, non-deleted, moderation-visible PUBLIC Episodes participate as neighbors. Draft, archived, deleted, hidden, and UNLISTED candidates are skipped. A current UNLISTED Episode returns both neighbors as null.

The authoritative tuple is:

`sort_order ASC, episode_number ASC, id ASC`

Executable coverage passes for first, middle, last, single, tied sort order, all ineligible-neighbor classes, exact cross-creator/cross-Story combinations, Unicode slugs, lifecycle concealment, moderation restore, and generic 404 details.

## SQL and command-count evidence

The store issues one parameterized EF Core `SqlQuery` statement. It uses a materialized current-Episode CTE and two lateral `LIMIT 1` neighbor seeks. It does not use graph loading, lazy loading, `Include`, N+1, window rank/count, a full Story sequence scan, or a fallback query. Slug values are interpolated through EF's `FormattableString` parameterization; there is no caller-controlled SQL fragment.

`Navigation_UsesExactlyOneSqlCommandForSuccessBoundariesUnlistedAndNotFound` proves one reader command after response serialization for success, first/middle/last boundaries, UNLISTED, and 404. The timeout test also observes exactly one reader command and no partial navigation payload. DTO construction after `SingleOrDefaultAsync` cannot trigger serialization-time database access.

## Migration and index review

Migration `20260801155124_AddReaderNavigationAdjacencyIndex` contains one operation: creation of the partial covering index `IX_episodes_reader_navigation_adjacency` on `(story_id, sort_order, episode_number, id)`, including `title` and `slug`, for eligible PUBLIC rows. `Down` removes only that index. The model configuration, designer, and snapshot agree. Historical migrations are unchanged.

Classification: **justified optimization**. It is not required for correctness, and the recorded pre-index warm result still met the 150ms budget. It is justified by the recorded last-Episode plan improvement from 96.509ms and 23,532 shared blocks to 0.158ms and zero shared reads, while avoiding a global Episode scan. The cost is bounded to index storage/write maintenance for eligible PUBLIC rows.

Operational limitation: normal transactional index creation can take a write lock during a future production deployment. That deployment concern does not make the additive local migration unsafe, but production rollout planning should account for it.

## Performance evidence

The one-million-Episode evidence was not reseeded because neither the fixture nor query changed after its recorded proof. The reviewed executable fixture and decision-document hashes are recorded above. Reused target-scale evidence remains:

- 10,000 Episodes in the target Story and 990,000 unrelated Episodes
- cold combined p95 26.85ms
- warm combined p95 3.32ms
- no Episode sequential scan, window scan, unbounded sort, or unrelated-Episode scan
- exactly one SQL command per measured request

Fresh bounded evidence used an existing 22-Episode Story and 90 HTTP requests across first/middle/last positions:

- combined p50 10.65ms
- combined p95 12.21ms
- maximum 14.59ms
- response sizes 529-639 bytes

This bounded result verifies current runtime behavior but does not replace the reused one-million-row plan evidence.

## Concurrency and snapshot review

The complete response is produced by one PostgreSQL statement and therefore one statement snapshot. Coordinated tests pass for reorder, neighbor hide, neighbor archive, neighbor delete, and current PUBLIC-to-UNLISTED commits. Each in-flight result is either a valid before or valid after state, never a torn current/previous/next combination; a retry observes the latest committed state. No advisory lock, explicit transaction lock, or retry/fallback query was added.

Evidence gap: current-Episode hide/archive/delete races are not separately enumerated as executable cases. The same one-statement snapshot property applies, and current lifecycle concealment is covered outside a race, so this is a non-blocking review concern rather than a demonstrated correctness defect.

## Timeout, cache, and OpenAPI

- Named `reader-navigation` timeout: exactly two seconds
- Request cancellation token reaches EF Core/Npgsql
- Forced PostgreSQL lock returns 504 `application/problem+json`
- No partial navigation object and no fallback command
- Successful navigation returns `Cache-Control: no-store`; live generic 404 returned `no-cache,no-store`
- Reader State GET responses return `Cache-Control: private, no-store`
- Endpoint is anonymous and has no navigation-specific limiter or 429 OpenAPI contract
- Runtime OpenAPI test passed in the focused suite

## Reader State consistency and privacy

Paged and per-Story progress reads now share one eligibility predicate covering the persisted Episode/Story relationship, Published state, deletion, and moderation visibility. Inaccessible page items are omitted; inaccessible per-Story targets return generic 404. Neither query guesses a replacement Episode. Controller actor identity comes only from verified JWT claims. Existing unique `(user_id, story_id)` persistence keeps one latest Episode per user per Story, and User A/B isolation tests pass. No History deletion endpoint was added.

## Fresh validation

- `dotnet restore NovelVerseApi.slnx`: pass, all projects current
- Release solution build: pass, 0 warnings, 0 errors
- Exact Reader Navigation/Reader State focused tests: 27/27 pass, 0 skipped
- Runtime OpenAPI test: pass within the focused run
- Disposable migration-from-zero/Release proof: 1/1 pass
- Full backend run 1: 188/188 pass, 0 skipped, 1m12s
- Full backend run 2: 188/188 pass, 0 skipped, 1m09s
- Final backend test total per full run: 188
- NuGet direct vulnerability scan: 0 findings
- NuGet direct plus transitive vulnerability scan: 0 findings
- Local vertical-slice smoke after rebuild: pass
- Initial `git diff --check`: pass; final status and hash comparison are recorded in the final review report

The opt-in million-row test returns immediately when its gate is absent; it is counted by xUnit but was not represented as a fresh scale run.

## Security review

- Critical: none found
- High: none found in the backend implementation
- Medium: none found in the backend implementation
- Low: none found
- Informational: the production deployment lock characteristic of non-concurrent index creation and the current-transition race-test gap described above

Reviewed controls include IDOR/cross-owner concealment, cross-Story matching, lifecycle leakage, UNLISTED-neighbor disclosure, parameterized SQL, cache directives, JWT-only Reader State identity, timeout partial-response behavior, bounded pagination, and absence of sensitive response fields.

## Review checklist and verdict

- [x] Additive dedicated navigation endpoint
- [x] Exact minimal contract and runtime OpenAPI
- [x] Authoritative lifecycle/order behavior
- [x] One parameterized SQL command
- [x] PUBLIC adjacency and direct-only UNLISTED
- [x] Timeout, cancellation, cache, and generic concealment
- [x] Safe additive migration and justified index
- [x] Reader State parity and private cache policy
- [x] Focused, clean-database, and two full backend runs pass
- [x] NuGet scans clean
- [x] Cross-stack Browser E2E passes twice consecutively
- [x] Frontend session-transition privacy blockers resolved

## Blocker-closure addendum

The failed-review record above remains the historical review baseline. During blocker closure:

- no backend source, navigation query, migration, snapshot, package, or lockfile was changed;
- the navigation performance fixture retained SHA-256 `9DC5580ED4964A5363774DBE556F08DB202BEBDF49565499EBA3E66BBBB23CCF`;
- the adjacency migration retained SHA-256 `7DABFECC5EF7EF95D319713DAF57C26CEF11B40147F1B8574AC42A41789BC6E8`;
- the previously approved clean-database Release proof and one-million-Episode performance proof were reused because their product/query/migration inputs were unchanged;
- a fresh restore and Release build passed with 0 warnings and 0 errors;
- fresh Reader Navigation/Reader State filtering passed 28/28 with 0 skipped;
- the exact backend test project passed 188/188 with 0 skipped;
- the direct/transitive NuGet vulnerability scan reported no vulnerable packages;
- EF listed all 13 migrations with no pending marker, and the long-lived PostgreSQL container remained healthy;
- after the response collector's Strict Mode replacement-lifecycle classification was corrected and covered, the final complete real-stack Browser E2E passed twice consecutively in 50.6s and 50.6s, reaching `readerLibrarySessionIsolationVerified: true`, `readingProgressSessionIsolationVerified: true`, and `mockFallbackDetected: false` both times.

Backend 14A remains independently architecture-aligned, and the cross-stack blockers that previously withheld approval are closed. The remaining current-Episode race enumeration and production index-deployment planning notes remain accepted follow-ups, not release blockers.
