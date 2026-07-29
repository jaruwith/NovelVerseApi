# Epic 12C Architecture Evidence

This document is an evidence package for independent architecture review. It does not grant architecture approval.

## 1. Epic scope

Epic 12C implements authenticated Story Like/Unlike and Creator Follow/Unfollow relationships as durable PostgreSQL facts. Relationship rows are authoritative; counts are derived when verification requires them. The implemented UI is limited to Story Detail. Notifications, an outbox worker, public social lists, public counters, feeds, Popular/Trending, Recommendations, comments/reviews, blocking, and creator analytics are outside this implementation.

## 2. Approved architecture summary

- A Story Like is one relational current-state row per `(UserId, StoryId)`.
- A Creator Follow is one relational current-state row per `(FollowerUserId, CreatorProfileId)`.
- The verified JWT actor is authoritative and anonymous mutation is unsupported.
- PostgreSQL uniqueness plus transaction-scoped locking protects idempotent toggles.
- Story/Profile rows do not contain permanent social counters.
- Moderation retains relationships but conceals public projections.
- Notification delivery and durable event/outbox processing remain deferred.

The implementation follows the selected relational current-state strategy. The deviations and incomplete contract details found during evidence review are recorded below rather than treated as implemented behavior.

## 3. Changed-file inventory

### Backend

| Area | File | Purpose |
|---|---|---|
| Domain | `NovelVerse.Domain/Entities/StoryLike.cs` | Defines the current Like relationship and UTC timestamps. |
| Domain | `NovelVerse.Domain/Entities/CreatorFollow.cs` | Defines the follower-to-CreatorProfile relationship and UTC timestamps. |
| Application | `NovelVerse.Application/Features/Social/SocialContracts.cs` | Defines social state DTOs and the application-owned service contract. |
| Infrastructure | `NovelVerse.Infrastructure/Configurations/SocialConfigurations.cs` | Configures tables, restrictive FKs, uniqueness, and lookup indexes. |
| Infrastructure | `NovelVerse.Infrastructure/Persistence/SocialEngagementService.cs` | Implements eligibility, idempotent mutations, state reads, and advisory locking. |
| Infrastructure | `NovelVerse.Infrastructure/Persistence/SocialPrivacyService.cs` | Implements internal, transactional, set-based account/privacy unlink. |
| Infrastructure | `NovelVerse.Infrastructure/Persistence/NovelVerseDbContext.cs` | Adds the two social DbSets. |
| Infrastructure | `NovelVerse.Infrastructure/DependencyInjection.cs` | Registers Social mutation and privacy services. |
| API | `NovelVerse.Api/Controllers/SocialEngagementController.cs` | Exposes authenticated mutation and anonymous-safe state routes. |
| API | `NovelVerse.Api/Controllers/DevelopmentSocialController.cs` | Exposes a Development-only authenticated current-viewer privacy verification route; it is absent outside Development. |
| API | `NovelVerse.Api/Extensions/ServiceCollectionExtensions.cs` | Adds the `social-mutation` fixed-window limiter. |
| Migration | `NovelVerse.Infrastructure/Persistence/Migrations/20260728112200_AddSocialEngagementFoundation.cs` | Creates social tables, FKs, and indexes. |
| Migration | `NovelVerse.Infrastructure/Persistence/Migrations/20260728112200_AddSocialEngagementFoundation.Designer.cs` | Captures EF migration metadata. |
| Migration | `NovelVerse.Infrastructure/Persistence/Migrations/NovelVerseDbContextModelSnapshot.cs` | Adds the current Social model. |
| Tests | `NovelVerse.Api.Tests/Social/SocialIntegrationTests.cs` | Covers idempotency, races, rate limiting, and runtime OpenAPI. |
| Tests | `NovelVerse.Api.Tests/Social/SocialCleanDatabaseReleaseTests.cs` | Proves migration from zero and the real Release API lifecycle. |
| Documentation | `docs/development/EPIC_12C_SOCIAL_ENGAGEMENT_FOUNDATION.md` | Documents implementation and clean-database results. |
| Documentation | `docs/development/EPIC_12C_ARCHITECTURE_EVIDENCE.md` | Collects this independent-review evidence. |

`NovelVerse.Api.Tests/AssemblyInfo.cs` and `docs/development/TEST_INFRA_STABLE_BACKEND.md` are intentional, previously approved TEST-INFRA-001 changes rather than Epic 12C product changes. There is no Epic 12C backend script diff. `Program.cs` had filtered content identical to `HEAD`; refreshing Git index metadata removed its line-ending-only status without changing bytes or DEV-ENV behavior.

### Frontend

| Area | File | Purpose |
|---|---|---|
| API/session | `src/features/novel-editor/api.ts` | Adds typed Like/Unlike/Follow/Unfollow/state calls while reusing centralized bearer refresh and session clearing. |
| Story Detail UI | `src/features/public-discovery/StoryDetail.tsx` | Adds minimal server-confirmed Like and Follow controls. |
| Tests | `src/features/public-discovery/publicDiscovery.test.tsx` | Adds anonymous gating and authenticated server-confirmed mutation tests. |
| Browser E2E | `scripts/test-local-vertical-slice.mjs` | Adds real UI, JWT, PostgreSQL, race, moderation, isolation, and 429 assertions. |
| Documentation | `docs/architecture/SOCIAL_GRAPH_FRONTEND_CONTRACT.md` | Records the implemented frontend boundary. |

No separate Like/Follow component or authentication-state module was added; Story Detail reuses the existing API/session layer.

## 4. Data model evidence

The migration and PostgreSQL catalog proof establish:

- `story_likes`: `Id`, `UserId`, `StoryId`, `created_at`, and `updated_at`;
- primary key `PK_story_likes`;
- restrictive User and Story foreign keys;
- unique `IX_story_likes_UserId_StoryId`;
- count lookup `IX_story_likes_StoryId`;
- the unique index begins with `UserId`, supporting current-user/privacy lookup without an additional list feature;
- `creator_follows`: `Id`, `FollowerUserId`, `CreatorProfileId`, `created_at`, and `updated_at`;
- primary key `PK_creator_follows`;
- restrictive follower User and CreatorProfile foreign keys;
- unique `IX_creator_follows_FollowerUserId_CreatorProfileId`;
- `IX_creator_follows_CreatorProfileId` for derived counts;
- `IX_creator_follows_FollowerUserId` for follower/privacy lookup.

Self-follow is enforced by comparing the profile owner to the verified actor in the application service. A database check is intentionally absent because User and UserProfile IDs are separate key domains. There is no `stories.like_count` or `user_profiles.follower_count`, and there is no second social fact store.

Historical migrations have no textual changes. The additive Social migration follows the Engagement migrations and is the twelfth and final migration. The clean proof reports no pending migrations.

## 5. Authorization and privacy evidence

- Mutation controllers are bearer-authenticated.
- Actor IDs come only from `User.GetUserId()` and are not request-body, query, or custom-header fields.
- Unlike/Unfollow predicates include the verified actor, so one user cannot delete another user's row.
- Anonymous browser controls redirect to sign-in; direct anonymous mutation returns 401.
- Public state responses contain only `targetId`, `isActive`, and `updatedAt`; no liker/follower identities are exposed.
- Social tables contain no IP, cookie, anonymous digest, token, or fingerprint fields.
- Central API refresh handles bearer renewal; terminal 401 clears stored session tokens.

- `ISocialPrivacyService.UnlinkUserAsync` accepts a trusted internal UserId only; there is no production arbitrary-user cleanup endpoint.
- Cleanup removes the deleting user's outgoing Likes/Follows and incoming Follows to CreatorProfiles they own using set-based deletes.
- Cleanup is idempotent and owns a transaction or participates in an existing account-deletion transaction.
- PostgreSQL tests prove ordinary-user hard deletion after cleanup, owned CreatorProfile deletion after incoming-Follow cleanup, unrelated-viewer preservation, restrictive-FK preservation, and no orphan Social rows.
- A Development-only current-viewer unlink route exists solely for real Browser verification and is excluded outside Development.

## 6. Moderation evidence

- Like creation uses the same published/public/not-deleted/moderation-visible Story predicate used by Like-state projection.
- The clean proof found and fixed a prior hidden-Story state leak; a hidden Story now returns generic 404 from the Like-state route while retaining its Like row.
- Follow creation and slug-based state resolve only visible CreatorProfiles.
- Browser and clean-database tests prove hide retains relationships and restore re-exposes the correct viewer state.
- CreatorProfile moderation does not automatically hide authored Stories.
- Ordinary social mutations do not write moderation audits.

Unlike and Unfollow deliberately perform actor-scoped idempotent deletion without requiring an active relationship or publicly visible target. This does not expose retained state and cannot remove another actor's row. DELETE therefore returns the same successful inactive state for an absent relationship; runtime OpenAPI now documents that behavior rather than advertising unreachable target/conflict responses.

## 7. Concurrency design and evidence

Every mutation opens a PostgreSQL transaction and first acquires `social-actor:{UserId}`. Like/Unlike then acquires `like:{UserId}:{StoryId}`; Follow/Unfollow acquires `social-profile:{CreatorProfileId}`. Privacy cleanup acquires the same actor key, then owned-profile keys in sorted identifier order. The interpolated key is sent as a SQL parameter to `hashtextextended`, not concatenated into SQL.

The account lock serializes one viewer's mutations with permanent-deletion cleanup. The profile lock serializes incoming Follow/Unfollow with owned-profile cleanup. Locks are transaction-scoped and released on commit, rollback, or disposal. Ordering is consistently actor then relationship/profile; cleanup does not acquire other followers' actor locks, so the design introduces no apparent lock cycle. Different actors targeting different profiles/Stories remain independent; one actor's Social mutations are intentionally serialized.

PostgreSQL tests prove same-state concurrency, opposite-state races, independent users, count/row agreement, self-follow rejection, no duplicate rows, and no expected uniqueness 500. Browser E2E additionally proves concurrent Like and Follow from two pages settle to one row.

Account/privacy deletion now shares Social locks. A coordinated test holds the deletion transaction boundary while racing Like and Follow; after cleanup and user deletion commit, both waiting HTTP mutations return 401, create no row, and produce no FK error/500. Moderation still does not share these locks, so hide-versus-mutation eligibility follows transaction commit order; uniqueness, FK integrity, and concealment remain intact.

The advisory-lock design is appropriate for the current foundation, with the low-probability `hashtextextended` collision limitation causing only transient over-serialization.

## 8. Rate-limit evidence

`social-mutation` is a fixed window of 20 permits per minute, partitioned by `social:` plus the verified JWT `sub` for authenticated mutations. Queueing is disabled. Integration and Browser tests prove:

- normal and repeated idempotent operations succeed;
- the twenty-first actor request is rejected with 429;
- runtime media type is `application/problem+json` and the body is Problem Details;
- rejected Follow deletion leaves the existing row and count intact;
- a second authenticated actor has a separate bucket;
- public Story Detail remains available after 429;
- anonymous mutation remains 401 and creates no relationship.

The policy is attached only to the four PUT/DELETE mutation actions. Forty authenticated state reads do not consume the bucket; exactly 20 subsequent mutations succeed, the next mutation returns 429, and state GET plus public Story Detail remain readable. No separate Social read limiter was added.

## 9. Runtime OpenAPI evidence

The live Development document at `/openapi/v1.json` contains:

- `PUT`/`DELETE /api/v1/stories/{storyId}/like`;
- `PUT`/`DELETE /api/v1/creators/{creatorProfileId}/follow`;
- `PUT`/`DELETE /api/v1/creators/by-slug/{slug}/follow`;
- `GET /api/v1/social/stories/{storyId}/like-state`;
- `GET /api/v1/social/creators/by-slug/{slug}/follow-state`.

All mutation operations declare bearer security and have no request body or actor/count field. PUT Like documents 200/401/404/429. PUT Follow by ID and slug additionally documents the implemented self-follow 400. Idempotent DELETE documents 200/401/429 and no longer advertises unreachable 404/409 responses. Success exposes only `application/json` with `SocialStateResponse`; every error exposes only `application/problem+json` with Problem Details. State GET routes document 200 and generic 404 without consuming the mutation policy.

Runtime assertions read `/openapi/v1.json` and enforce those exact status/media matrices. `SocialStateResponse` contains only `targetId`, `isActive`, and `updatedAt`. No Notification, Popular, Trending, Recommendation, or social-feed path exists. The prior runtime drift is closed.

## 10. Frontend behavior evidence

Story Detail fetches public content separately from viewer-specific Social state. Social mutations are server-confirmed: the component changes `liked`/`following` only from successful response state. A shared busy flag disables both controls during a mutation, preventing ordinary duplicate clicks. Buttons expose `aria-pressed`. Anonymous clicks redirect to login, and failures never replace Story content or create mock data. No count or identity list is rendered, and no `dangerouslySetInnerHTML` was added.

Viewer state is fetched only for a current session. Central token store/clear operations publish an in-page session-change event: logout/terminal 401 immediately clears both Social states, while login refetches both state endpoints. There is no shared public server cache containing viewer state.

Expected mutation errors reconcile explicitly:

- 400 self-follow conceals Follow and reports a safe user-facing message;
- 401 clears both viewer states and transitions future action to sign-in behavior while retaining Story content;
- Story Like/state 404 uses generic unavailable rendering;
- Creator Follow/state 404 conceals only Follow control while independently visible Story content remains;
- 409 refetches the affected authoritative state once and retains prior confirmed state if that refetch fails;
- 429 and network failure retain the last server-confirmed relationship and Story content.

Focused tests prove each path, auth transitions, viewer isolation, loading/duplicate suppression, and `aria-pressed`.

## 11. Browser E2E evidence

`npm run test:e2e:local` uses Playwright Chromium, the real frontend, the supported Release API, JWT authentication, and direct PostgreSQL inspection. The closure run passed in 46.7 seconds and reported:

- anonymous Like/Follow gating and no identity-list leakage;
- Like/Unlike through the UI with one/zero rows and derived counts;
- Follow/Unfollow through the UI with one/zero rows and derived counts;
- concurrent two-page Like/Follow uniqueness;
- self-follow HTTP 400 and zero row;
- Story and CreatorProfile moderation retention/restore;
- terminal 401 immediately clearing viewer state while Story content and persisted relationships remain;
- logout and User B/User C viewer isolation;
- a real actor-partition 429 while state GET, Story Detail, and reader remain usable;
- Development-only current-viewer privacy unlink removing User B rows, preserving User C truth, and succeeding idempotently;
- Discovery, Story Detail, NOVEL, COMIC, VIDEO, Bookmark, Library, Continue Reading, Progress, Moderation, and Engagement regressions;
- `mockFallbackDetected: false`;
- no out-of-scope Popular/Trending/Recommendation/Notification/social-feed UI.

## 12. Clean-database Release evidence

`SocialCleanDatabaseReleaseTests.EmptyDatabaseSupportsReleaseApiSocialLifecycleAndModerationRetention`:

- owns a PostgreSQL 16 Testcontainers container and unique database;
- proves zero application tables and no migration-history table before migration;
- applies all 12 migrations from zero, ending once at `20260728112200_AddSocialEngagementFoundation`;
- reports no pending migration;
- validates tables, PKs, restrictive FKs, uniqueness/count/privacy indexes, and absent counter columns through PostgreSQL catalogs;
- starts `NovelVerse.Api/bin/Release/net10.0/NovelVerse.Api.dll` as the actual child API;
- requires five consecutive health 200 responses;
- reaches runtime OpenAPI and runs the existing API smoke with `PASS`;
- exercises real authenticated Like/Unlike/Follow/Unfollow twice each;
- verifies self-follow 400 Problem Details;
- proves moderation retention and hidden-state concealment;
- resolves the registered Social privacy abstraction on the migrated-from-zero database;
- proves ordinary-user outgoing cleanup, idempotent repeat, unrelated-user preservation, and hard deletion with restrictive FKs;
- removes incoming Follows inside an owned-CreatorProfile deletion transaction and verifies no orphan;
- proves `Story.updated_at`, Engagement rows, and moderation audits are unchanged by ordinary Social mutation;
- cleans the exact child, temporary media, port, and disposable database.

The focused closure proof passed in 11.4 seconds. The long-lived development PostgreSQL container retained its identity/database and complete 12-migration history.

Shutdown nuance: the helper attempts `CloseMainWindow`; a headless Windows child normally has no close window, so it uses a bounded exact-process-tree termination fallback. It proves deterministic orphan-free cleanup, but it is not evidence that the ASP.NET host completed a graceful application-lifetime shutdown.

## 13. Regression evidence

The backend project covers Identity, Story, Episode, Novel Content, Media Assets, Comic, Video, Discovery, Reader Library/Progress, Moderation, Engagement, Social, migration, OpenAPI, health, and smoke. The frontend suite includes all existing reader/editor/library/moderation/engagement tests plus focused Social error/auth reconciliation. The full Browser E2E passed all cross-stack regression flags listed above.

No notification delivery, outbox worker, public list, feed, additional reaction, public counter, Popular, Trending, or Recommendation implementation was found in backend routes or the new API-backed Story Detail surface.

The production build still contains pre-existing static mock/demo routes outside the API-backed Social surface. Epic 12C did not add or modify them, and the real Social/reader Browser flow reports no mock fallback.

## 14. Security findings

### Critical

None found.

### High

None found.

### Medium

None found.

### Low

- Coordinated moderation-hide races remain governed by commit ordering rather than shared Social lifecycle locks.
- Headless clean-proof shutdown uses exact-process termination when graceful window close is unavailable.

### Informational

- Advisory lock hashes can theoretically collide and transiently serialize unrelated keys; they cannot create duplicate truth.
- The repository has no production account-deletion endpoint/orchestrator; future Identity deletion must invoke the implemented internal Social cleanup inside its transaction.
- The Development-only current-viewer privacy route is test infrastructure and is excluded outside Development.
- The Follow slug state response uses the common DTO and returns an empty `targetId`; the frontend only consumes `isActive`.

No SQL injection, client actor override, cross-user deletion, raw-IP persistence, identity-list exposure, secret logging, tracked token, or race-created duplicate row was found.

## 15. Validation commands and totals

Backend:

```powershell
dotnet restore C:\work\NovelVerseApi\NovelVerse.Api.Tests\NovelVerse.Api.Tests.csproj
dotnet build C:\work\NovelVerseApi\NovelVerse.Api.Tests\NovelVerse.Api.Tests.csproj -c Release --no-restore
dotnet test C:\work\NovelVerseApi\NovelVerse.Api.Tests\NovelVerse.Api.Tests.csproj -c Release --no-build --logger "console;verbosity=normal"
dotnet list C:\work\NovelVerseApi\NovelVerseApi.slnx package --vulnerable --include-transitive
git diff --check
```

Result: Release build 0 warnings/errors. Two consecutive full-project runs passed 144/144 with 0 failed and 0 skipped: 54.38 seconds and 55.20 seconds wall-clock, with no manual cleanup between runs. The focused Social suite passed 14/14 and the clean-database Release proof passed 1/1. The NuGet advisory query found zero vulnerable packages.

Local runtime:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\start-local-api.ps1 -Action start
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File .\scripts\smoke-local-vertical-slice.ps1 -ApiBaseUrl http://localhost:5039
```

Result: five consecutive health 200s, frontend 200, runtime OpenAPI reachable, and smoke `PASS`. An initial smoke attempt used an incorrect temporary local database password and failed with PostgreSQL `28P01`; restarting through the same supported contract with the named container's existing credential resolved the environment error.

Frontend:

```powershell
npm install
npm run lint
npm run typecheck
npm test
npm run build
npm run test:e2e:local
npm audit --json
git diff --check
```

Result: install unchanged; lint and typecheck passed; 80/80 tests passed (Vitest 1.86 seconds); the production build passed; Browser E2E passed in 46.7 seconds and included the privacy-unlink, exhausted-mutation-quota read-isolation, and session-invalidation deltas; npm audit returned zero vulnerabilities across 550 dependencies.

## 16. Known limitations

- No notification delivery or transactional outbox worker.
- No transition-result contract that distinguishes newly created from already present for a future notification producer.
- No public liker/follower lists or public counts.
- No comments, reviews, blocking, feed, Popular/Trending, Recommendations, or creator analytics dashboard.
- No historical Like/Follow churn.
- No full creator-profile Social UI; Follow is located on Story Detail.
- No denormalized counters or external Social infrastructure.
- No production account-deletion endpoint; the implemented privacy service is the required internal integration point.

## 17. Remaining risks

- A future permanent Identity deletion workflow must call `ISocialPrivacyService` inside its authoritative deletion transaction.
- Mutation-versus-moderation races remain an explicit commit-order policy; public concealment is still enforced after hide commits.
- The actor-level lock serializes one viewer's independent Social mutations; measure before changing this foundation strategy.

## 18. Deviations from architecture

| Deviation | Classification |
|---|---|
| No explicit transition-result/outbox-ready application result | Intentional deferred boundary with future application-contract work |
| No production account-deletion endpoint/orchestrator | Intentional scope boundary; internal unlink integration point is implemented and tested |
| DELETE returns idempotent 200 for an absent relationship | Intentional and now documented in runtime OpenAPI |
| No shared Social/moderation lifecycle lock | Acceptable commit-order limitation; concealment remains authoritative |
| Clean proof uses forced exact-child fallback on headless Windows | Operational limitation |

No relational schema redesign, duplicate Creator entity, permanent counter, public identity list, recommendation score, or notification delivery deviation was found.

## 19. Git state

Both repositories are on local `feature/social-engagement-foundation` branches with no upstream, no staged files, and intentional uncommitted work. Their HEADs remain the approved architecture tips:

- backend `aa055f213ba83f8f47792f7b170acca01c1ad112`;
- frontend `784513733f7d858e799d0e9f313f319544e62280`.

Both are 0/0 against their pushed `feature/social-engagement-architecture` baselines. A live `ls-remote` check found no `feature/social-engagement-foundation` branch in either origin. No commit, push, merge, or tag was created during implementation or this evidence pass. Generated build output, screenshots, traces, videos, dumps, tokens, cookies, Data Protection keys, temporary media, and `.env.local` are not tracked.

## 20. Independent-review checklist

- [x] Approved architecture documents inspected.
- [x] Complete changed-file inventory captured.
- [x] Domain/application/infrastructure/API boundaries reviewed.
- [x] PostgreSQL schema and migration-from-zero verified.
- [x] Authorization, IDOR, privacy, and concealment reviewed.
- [x] Advisory-lock scope and deadlock risk reviewed.
- [x] Concurrency and rate-limit tests executed.
- [x] Runtime OpenAPI read from the running API.
- [x] Frontend state/cache/error behavior inspected.
- [x] Real Social Browser E2E and regressions executed.
- [x] Clean-database Release proof reconciled to code/output.
- [x] Fresh NuGet and npm advisory scans completed.
- [x] Repository/process/container hygiene verified.
- [ ] Independent architect decision recorded.
