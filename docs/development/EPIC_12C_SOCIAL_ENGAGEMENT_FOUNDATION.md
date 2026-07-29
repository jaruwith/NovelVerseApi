# Epic 12C Social Engagement Foundation

## Implemented scope

Epic 12C adds authenticated Story Like/Unlike and Creator Follow/Unfollow relationships. `story_likes` and `creator_follows` are relational source-of-truth rows. Anonymous users cannot mutate them. There are no append-only social event tables, notification delivery, outbox workers, public follower lists, permanent counters, or ranking features.

The migration is `20260728112200_AddSocialEngagementFoundation`. Both tables use restrictive foreign keys, UTC timestamps, unique natural-key indexes, and target/actor lookup indexes. Self-follow is rejected by the application service. Counts, if needed by a future projection, are derived from eligible current rows rather than stored columns.

## API and behavior

- `PUT/DELETE /api/v1/stories/{storyId}/like`
- `PUT/DELETE /api/v1/creators/by-slug/{creatorSlug}/follow`
- ID-based CreatorProfile routes are also available for stable internal callers.

JWT identity is authoritative. Like and Follow are idempotent; repeated Like/Follow and Unlike/Unfollow are safe no-ops. Creation and state reads for hidden, private, unpublished, deleted, or inaccessible targets return generic not-found behavior. Self-follow returns validation failure. Expected future notification consumers can distinguish created/removed transitions without direct notification coupling.

PUT operations validate target eligibility: Like and Follow return generic 404 for unavailable targets, and self-follow returns HTTP 400 Problem Details. DELETE is deliberately actor-scoped and idempotent: repeated Unlike/Unfollow returns HTTP 200 with inactive state even when the relationship is already absent. DELETE never accepts an actor ID and cannot remove another viewer's row.

Only the four mutation operations use `social-mutation`. The policy allows 20 authenticated mutations per actor per fixed one-minute window with no queue. State GET routes and public Story Detail do not consume that bucket. A rejected mutation returns HTTP 429 `application/problem+json` and leaves relational truth unchanged.

## Moderation and privacy

Hiding a Story or creator profile does not delete relationship rows, but public social mutation and projections are unavailable while hidden. Restoring makes retained state eligible again. `ISocialPrivacyService.UnlinkUserAsync` is the internal application boundary for account/privacy deletion orchestration. It removes outgoing Story Likes and Creator Follows plus incoming Follows to CreatorProfiles owned by the deleting user. The implementation is set-based, cancellable, idempotent, and either owns a transaction or participates in the caller's existing transaction so incoming Follows are removed before an owned CreatorProfile is deleted. Restrictive foreign keys remain unchanged.

Social mutations and privacy cleanup share transaction-scoped account locks; Follow/Profile deletion additionally shares a profile lock. A permanent deletion transaction calls cleanup, establishes the user/profile deletion boundary, and commits as one unit. Mutations waiting behind that boundary revalidate the user or profile and cannot recreate an orphan relationship. There is no production arbitrary-UserId cleanup endpoint. Development Browser E2E uses a Development-only, authenticated current-viewer unlink route that is excluded outside Development.

The clean-database proof found and corrected one concealment defect: the Story Like-state query originally read the retained relationship without first validating current public Story eligibility. It now uses the same published/public/not-deleted/moderation-visible Episode-bearing Story predicate as Like creation. A hidden Story therefore keeps its relationship row while its Like-state endpoint returns the same generic not-found behavior as the public Story projection.

## Frontend

Story Detail has minimal Like/Unlike and Follow/Unfollow controls. They require authentication, use server-confirmed state, suppress duplicate clicks, and leave reader content usable when social requests fail. Terminal 401 clears Like/Follow state and changes future interaction to sign-in behavior without removing public Story content. Story 404 uses the existing generic unavailable rendering; CreatorProfile 404 conceals only Follow controls. A 409 triggers one authoritative state refetch, while 429 and network failure retain the last server-confirmed state. Login/logout session events refetch or clear viewer state, so one viewer's state is not reused for another. Viewer-specific state is not cached in public responses. No public counts or social metadata are fabricated.

## Clean-database Release API proof

The reusable proof is:

```powershell
dotnet test C:\work\NovelVerseApi\NovelVerse.Api.Tests\NovelVerse.Api.Tests.csproj `
  -c Release `
  --no-build `
  --filter "FullyQualifiedName~SocialCleanDatabaseReleaseTests" `
  --logger "console;verbosity=detailed"
```

`NovelVerse.Api.Tests/Social/SocialCleanDatabaseReleaseTests.cs` owns a PostgreSQL 16 Testcontainers container with a unique database and masked, per-run credentials. Before migration it asserts that the `public` schema has no application tables and that `__EFMigrationsHistory` does not exist. It then applies the real EF Core migration chain from zero. The executed proof applied 12 migrations in approximately 1.24 seconds, ended at `20260728112200_AddSocialEngagementFoundation`, found that migration exactly once, and reported no pending migrations.

PostgreSQL catalog assertions verify:

- both `story_likes` and `creator_follows`, including their primary keys;
- restrictive User, Story, and CreatorProfile foreign keys;
- unique `(UserId, StoryId)` and `(FollowerUserId, CreatorProfileId)` indexes;
- Story/CreatorProfile count lookup indexes and the designed follower privacy lookup index;
- application-service self-follow enforcement (there is intentionally no database self-follow check because a User ID and UserProfile ID are different key domains);
- no `stories.like_count` or `user_profiles.follower_count` columns.

After migration, the proof starts the actual compiled API with:

```powershell
dotnet C:\work\NovelVerseApi\NovelVerse.Api\bin\Release\net10.0\NovelVerse.Api.dll
```

The child process receives explicit Development-only local configuration, an isolated Testcontainers connection string, a per-run JWT signing key, an ephemeral loopback HTTP port, and a temporary media root. No secret value is printed. The proof drains stdout/stderr, requires five consecutive `/api/v1/health` HTTP 200 responses, verifies runtime OpenAPI, and runs `scripts/smoke-local-vertical-slice.ps1` against that same process; smoke returned `PASS`.

Using real development JWT authentication and HTTP endpoints, the proof creates activated Creator, ordinary-user, moderator, and preservation fixtures plus a published Story and Episode. It verifies Like/Unlike and Follow/Unfollow twice in each direction, one-or-zero persisted relationship rows as appropriate, derived relational counts of one or zero, and HTTP idempotency without 500 responses. Creator self-follow returns HTTP 400 Problem Details and creates no row. Story and CreatorProfile hide/restore operations retain the relationship rows, conceal public social state while hidden, restore the correct viewer state afterward, and preserve independent authored-Story visibility for CreatorProfile moderation.

The same migrated-from-zero database resolves the registered `ISocialPrivacyService`, removes only the deleting ordinary user's outgoing relationships, preserves another viewer's Like and Follow, and proves repeated cleanup is a no-op. In an explicit account/profile transaction it removes incoming Follows before deleting the owned CreatorProfile, preserves an unrelated CreatorProfile/Follow, and verifies no orphan relationship remains. Restrictive FK catalog assertions are unchanged.

The proof also snapshots `Story.updated_at`, all engagement source/aggregate row counts, and moderation-audit count before ordinary social mutations. Those values remain unchanged until the proof deliberately performs moderation. In `finally`, it stops the exact child API process, drains output readers, removes its temporary media directory, and disposes its PostgreSQL container. The long-lived `novelverse-postgres` development container retained the same container identity and database OID, stayed ready, and remained at the complete 12-migration chain ending in the Social Engagement migration.

## Validation and limitations

The implementation preserves Identity, Discovery, Readers, Library, Progress, Moderation, and Engagement. PostgreSQL-backed Social tests cover authorization, idempotency, concurrency, account-deletion races, restrictive-FK cleanup, self-follow protection, mutation-only rate limiting, runtime OpenAPI, hidden-target concealment, and the clean-database Release API lifecycle. Frontend tests cover 401/404/409/429 reconciliation and auth/viewer transitions. Real Browser E2E additionally proves quota-exhausted state GET, immediate 401 state clearing, current-viewer privacy unlink with unrelated-viewer preservation, and no mock fallback.

Known limitations are no notification delivery, transactional outbox worker, general production account-deletion endpoint/orchestrator, public liker/follower lists, comments/reviews, blocking, social feed, Popular/Trending, Recommendations, creator analytics dashboard, permanent counters, anonymous social mutation, or historical Like/Follow churn. The internal privacy boundary must be invoked inside any future permanent account-deletion transaction.
