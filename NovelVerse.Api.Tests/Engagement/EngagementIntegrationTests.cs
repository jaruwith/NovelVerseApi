using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using System.Text.Json.Serialization;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Engagement;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Engagement;

public sealed class EngagementIntegrationTests(PostgreSqlIdentityFixture fixture) : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) } };
    [Fact]
    public async Task AnonymousCookie_StartReplayAndChangedPayload_AreSafe()
    {
        var (story, _) = await PublishedNovel();
        var client = fixture.RequireFactory().CreateClient();
        var request = new StartEngagementSessionRequest(EngagementTargetType.Story, story.Id, Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var response = await client.PostAsJsonAsync("/api/v1/engagement/sessions", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("nv_engagement=", cookie); Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase); Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=2592000", cookie, StringComparison.OrdinalIgnoreCase);
        var first = await response.Content.ReadFromJsonAsync<EngagementSessionResponse>(Json);
        var replay = await client.PostAsJsonAsync("/api/v1/engagement/sessions", request);
        Assert.Equal(first!.SessionId, (await replay.Content.ReadFromJsonAsync<EngagementSessionResponse>(Json))!.SessionId);
        Assert.False(replay.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/v1/engagement/sessions",
            request with { TargetId = Guid.NewGuid() })).StatusCode);
        var deduplicated = await client.PostAsJsonAsync("/api/v1/engagement/sessions",
            request with { ClientSessionKey = Guid.NewGuid().ToString(), IdempotencyKey = Guid.NewGuid().ToString() });
        Assert.False((await deduplicated.Content.ReadFromJsonAsync<EngagementSessionResponse>(Json))!.CountedNewView);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var persisted = await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().EngagementSessions
            .AsNoTracking().SingleAsync(x => x.Id == first.SessionId);
        Assert.Null(persisted.UserId); Assert.NotNull(persisted.AnonymousViewerDigest);
        Assert.DoesNotContain(persisted.AnonymousViewerDigest!, cookie);
        var daily = await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .StoryEngagementDaily.AsNoTracking().SingleAsync(x => x.StoryId == story.Id);
        Assert.Equal(1, daily.StoryViewCount); Assert.Equal(1, daily.StoryUniqueViewerCount);
        Assert.Equal(0, daily.EpisodeSessionStarts);
    }

    [Fact]
    public async Task NovelActivity_IsIdempotentValidatesEvidenceAndUpdatesAggregates()
    {
        var (story, episode) = await PublishedNovel();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IEngagementService>();
        var viewer = new EngagementViewer(null, "test-anonymous-" + Guid.NewGuid());
        var started = await service.StartAsync(viewer, new(EngagementTargetType.Episode, episode.Id,
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        await db.EngagementSessions.Where(x => x.Id == started.SessionId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastActivityAt, DateTimeOffset.UtcNow.AddSeconds(-31)));
        db.ChangeTracker.Clear();
        var blockId = await db.EpisodeContentBlocks.Where(x => x.EpisodeId == episode.Id).Select(x => x.Id).SingleAsync();
        var activity = new EngagementActivityRequest(Guid.NewGuid().ToString(), 1,
            (await db.EngagementSessions.AsNoTracking().SingleAsync(x => x.Id == started.SessionId)).ClientSessionKey,
            EngagementActivityType.Completion, 30, 100, blockId, true,
            ReachedPosition: 1, TotalItems: 1);
        var accepted = await service.ActivityAsync(viewer, started.SessionId, activity, default);
        Assert.Equal(30, accepted.AcceptedActiveSeconds); Assert.True(accepted.Qualified); Assert.True(accepted.Completed);
        var replay = await service.ActivityAsync(viewer, started.SessionId, activity, default);
        Assert.Equal(EngagementSuppressionReason.Duplicate, replay.SuppressionReason);
        Assert.Equal(30, await db.EngagementActivityFacts.Where(x => x.SessionId == started.SessionId).SumAsync(x => x.AcceptedActiveSeconds));
        Assert.Equal(1, await db.EngagementActivityFacts.CountAsync(x => x.SessionId == started.SessionId));
    }

    [Fact]
    public async Task Schema_HasIdentityChecksUniquenessAndRetentionIndexes()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var tables = await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value" FROM information_schema.tables
            WHERE table_schema='public' AND table_name IN
            ('engagement_sessions','engagement_activity_facts','engagement_daily_viewers',
             'story_engagement_daily','episode_engagement_daily')
            """).SingleAsync();
        Assert.Equal(5, tables);
        var checks = await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value" FROM information_schema.table_constraints
            WHERE table_schema='public' AND constraint_type='CHECK' AND table_name LIKE 'engagement_%'
            """).SingleAsync();
        Assert.True(checks >= 2);
        var indexes = await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value" FROM pg_indexes
            WHERE schemaname='public' AND tablename LIKE '%engagement%'
            """).SingleAsync();
        Assert.True(indexes >= 12);
        var nullSafeUnique = await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value" FROM pg_indexes
            WHERE schemaname='public' AND tablename IN ('engagement_sessions','engagement_daily_viewers')
            AND indexdef ILIKE '%UNIQUE%' AND indexdef ILIKE '%NULLS NOT DISTINCT%'
            """).SingleAsync();
        Assert.Equal(3, nullSafeUnique);
    }

    [Fact]
    public async Task PrivacyErase_IsIdempotentAndPreservesNonIdentifyingRollup()
    {
        var (story, _) = await PublishedNovel();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IEngagementService>();
        var maintenance = scope.ServiceProvider.GetRequiredService<IEngagementMaintenanceService>();
        await service.StartAsync(new(story.CreatorUserId, null), new(EngagementTargetType.Story,
            story.Id, Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        var first = await maintenance.EraseAuthenticatedViewerAsync(story.CreatorUserId);
        Assert.Equal(1, first.Sessions); Assert.Equal(1, first.DailyViewers);
        Assert.Equal(new EngagementPrivacyResult(0, 0, 0),
            await maintenance.EraseAuthenticatedViewerAsync(story.CreatorUserId));
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(1, await db.StoryEngagementDaily.CountAsync(x => x.StoryId == story.Id));
    }

    [Fact]
    public async Task Cleanup_RemovesExpiredIdentitySourcesButPreservesRecentRollup()
    {
        var (story, _) = await PublishedNovel();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IEngagementService>();
        var maintenance = scope.ServiceProvider.GetRequiredService<IEngagementMaintenanceService>();
        var started = await service.StartAsync(new(null, "expired-" + Guid.NewGuid()), new(
            EngagementTargetType.Story, story.Id, Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var old = DateTimeOffset.UtcNow.AddDays(-91);
        await db.EngagementSessions.Where(x => x.Id == started.SessionId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.CreatedAt, old));
        await db.EngagementDailyViewers.Where(x => x.StoryId == story.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(v => v.CreatedAt, old));
        db.ChangeTracker.Clear();
        var result = await maintenance.CleanupAsync(DateTimeOffset.UtcNow, 10);
        Assert.Equal(1, result.Sessions); Assert.Equal(1, result.DailyViewers);
        Assert.Equal(1, await db.StoryEngagementDaily.CountAsync(x => x.StoryId == story.Id));
        Assert.Equal(new EngagementCleanupResult(0, 0, 0, 0, 0),
            await maintenance.CleanupAsync(DateTimeOffset.UtcNow, 10));
    }

    [Fact]
    public async Task OpenApi_DocumentsEngagementRoutesAndRateLimitResponse()
    {
        var client = fixture.RequireFactory().CreateClient();
        var json = await client.GetStringAsync("/openapi/v1.json");
        Assert.Contains("/api/v1/engagement/sessions", json);
        Assert.Contains("/activity", json); Assert.Contains("/end", json);
        Assert.Contains("\"429\"", json);
        Assert.DoesNotContain("anonymousViewerDigest", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RateLimits_BurstsWithoutAffectingReaderContentOrPersistingNetworkIdentity()
    {
        var (story, episode) = await PublishedNovel();
        var client = fixture.RequireFactory().CreateClient();

        // The first request establishes the protected anonymous credential. Normal reloads
        // remain below the credential-keyed partition's configured burst capacity.
        var first = await client.PostAsJsonAsync("/api/v1/engagement/sessions",
            new StartEngagementSessionRequest(EngagementTargetType.Story, story.Id,
                Guid.NewGuid().ToString(), Guid.NewGuid().ToString()));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        for (var index = 0; index < 30; index++)
        {
            var accepted = await client.PostAsJsonAsync("/api/v1/engagement/sessions",
                new StartEngagementSessionRequest(EngagementTargetType.Story, story.Id,
                    Guid.NewGuid().ToString(), Guid.NewGuid().ToString()));
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }

        var limitedStart = await client.PostAsJsonAsync("/api/v1/engagement/sessions",
            new StartEngagementSessionRequest(EngagementTargetType.Story, story.Id,
                Guid.NewGuid().ToString(), Guid.NewGuid().ToString()));
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedStart.StatusCode);
        Assert.Equal("application/problem+json", limitedStart.Content.Headers.ContentType?.MediaType);

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var profileSlug = await db.UserProfiles.Where(x => x.UserId == story.CreatorUserId)
            .Select(x => x.CreatorSlug).SingleAsync();
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"/api/v1/stories/{profileSlug}/{story.Slug}")).StatusCode);

        var activityClient = fixture.RequireFactory().CreateClient();
        var startResponse = await activityClient.PostAsJsonAsync("/api/v1/engagement/sessions",
            new StartEngagementSessionRequest(EngagementTargetType.Episode, episode.Id,
                Guid.NewGuid().ToString(), Guid.NewGuid().ToString()));
        var started = (await startResponse.Content.ReadFromJsonAsync<EngagementSessionResponse>(Json))!;
        var persisted = await db.EngagementSessions.AsNoTracking().SingleAsync(x => x.Id == started.SessionId);
        for (var sequence = 1; sequence <= 12; sequence++)
        {
            var accepted = await activityClient.PostAsJsonAsync(
                $"/api/v1/engagement/sessions/{started.SessionId}/activity",
                new EngagementActivityRequest(Guid.NewGuid().ToString(), sequence,
                    persisted.ClientSessionKey, EngagementActivityType.Heartbeat, 0, 0));
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }
        var factCount = await db.EngagementActivityFacts.CountAsync(x => x.SessionId == started.SessionId);
        var limitedActivity = await activityClient.PostAsJsonAsync(
            $"/api/v1/engagement/sessions/{started.SessionId}/activity",
            new EngagementActivityRequest(Guid.NewGuid().ToString(), 13,
                persisted.ClientSessionKey, EngagementActivityType.Heartbeat, 0, 0));
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedActivity.StatusCode);
        Assert.Equal(factCount, await db.EngagementActivityFacts.CountAsync(x => x.SessionId == started.SessionId));
        Assert.DoesNotContain(await db.EngagementSessions.Select(x => x.AnonymousViewerDigest).ToListAsync(),
            value => value is not null && (value.Contains("127.0.0.1") || value.Contains("::1")));
    }

    [Fact]
    public async Task ConcurrentStarts_AreIdempotentDeduplicatedAndDailyUnique()
    {
        var (story, _) = await PublishedNovel();
        var viewer = new EngagementViewer(null, "concurrent-" + Guid.NewGuid());
        var same = new StartEngagementSessionRequest(EngagementTargetType.Story, story.Id,
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        async Task<EngagementSessionResponse> Start(StartEngagementSessionRequest request)
        {
            await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IEngagementService>()
                .StartAsync(viewer, request, default);
        }

        var identical = await Task.WhenAll(Start(same), Start(same));
        Assert.Equal(identical[0].SessionId, identical[1].SessionId);

        var simultaneous = await Task.WhenAll(
            Start(same with { ClientSessionKey = Guid.NewGuid().ToString(), IdempotencyKey = Guid.NewGuid().ToString() }),
            Start(same with { ClientSessionKey = Guid.NewGuid().ToString(), IdempotencyKey = Guid.NewGuid().ToString() }));
        Assert.All(simultaneous, x => Assert.False(x.CountedNewView));

        await using var verify = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(1, await db.EngagementDailyViewers.CountAsync(x => x.StoryId == story.Id));
        var daily = await db.StoryEngagementDaily.SingleAsync(x => x.StoryId == story.Id);
        Assert.Equal(1, daily.StoryViewCount);
        Assert.Equal(1, daily.StoryUniqueViewerCount);
    }

    [Fact]
    public async Task ConcurrentEpisodeActivity_SuppressesStaleTabAndAggregatesAcceptedFactOnce()
    {
        var (_, episode) = await PublishedNovel();
        var viewer = new EngagementViewer(null, "tabs-" + Guid.NewGuid());
        EngagementSessionResponse older;
        EngagementSessionResponse newer;
        await using (var setup = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var service = setup.ServiceProvider.GetRequiredService<IEngagementService>();
            older = await service.StartAsync(viewer, new(EngagementTargetType.Episode, episode.Id,
                Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
            await Task.Delay(5);
            newer = await service.StartAsync(viewer, new(EngagementTargetType.Episode, episode.Id,
                Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
            var db = setup.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.EngagementSessions.Where(x => x.Id == older.SessionId || x.Id == newer.SessionId)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastActivityAt, DateTimeOffset.UtcNow.AddSeconds(-31)));
        }
        Guid blockId;
        string olderKey;
        string newerKey;
        await using (var read = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = read.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            blockId = await db.EpisodeContentBlocks.Where(x => x.EpisodeId == episode.Id).Select(x => x.Id).SingleAsync();
            olderKey = await db.EngagementSessions.Where(x => x.Id == older.SessionId).Select(x => x.ClientSessionKey).SingleAsync();
            newerKey = await db.EngagementSessions.Where(x => x.Id == newer.SessionId).Select(x => x.ClientSessionKey).SingleAsync();
        }
        async Task<EngagementActivityResponse> Send(Guid id, string clientKey)
        {
            await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IEngagementService>().ActivityAsync(viewer, id,
                new(Guid.NewGuid().ToString(), 1, clientKey, EngagementActivityType.Completion,
                    30, 100, blockId, true, ReachedPosition: 1, TotalItems: 1), default);
        }
        var results = await Task.WhenAll(Send(older.SessionId, olderKey), Send(newer.SessionId, newerKey));
        Assert.Equal(0, results.Single(x => x.SessionId == older.SessionId).AcceptedActiveSeconds);
        Assert.Equal(EngagementSuppressionReason.StaleTab,
            results.Single(x => x.SessionId == older.SessionId).SuppressionReason);
        Assert.Equal(30, results.Single(x => x.SessionId == newer.SessionId).AcceptedActiveSeconds);

        await using var verify = fixture.RequireFactory().Services.CreateAsyncScope();
        var dbVerify = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(30, await dbVerify.EngagementActivityFacts
            .Where(x => x.SessionId == older.SessionId || x.SessionId == newer.SessionId)
            .SumAsync(x => x.AcceptedActiveSeconds));
        var aggregate = await dbVerify.EpisodeEngagementDaily.SingleAsync(x => x.EpisodeId == episode.Id);
        Assert.Equal(30, aggregate.AcceptedActiveSeconds);
        Assert.Equal(1, aggregate.QualifiedViews);
        Assert.Equal(1, aggregate.CompletionCount);
    }

    [Fact]
    public async Task AnonymousAndAuthenticatedIdentities_RemainSeparateAndCannotClaimSessions()
    {
        var (story, _) = await PublishedNovel();
        var anonymous = new EngagementViewer(null, "transition-" + Guid.NewGuid());
        var authenticated = new EngagementViewer(story.CreatorUserId, null);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IEngagementService>();
        var anonymousSession = await service.StartAsync(anonymous, new(EngagementTargetType.Story,
            story.Id, Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        var authenticatedSession = await service.StartAsync(authenticated, new(EngagementTargetType.Story,
            story.Id, Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var sessions = await db.EngagementSessions.AsNoTracking()
            .Where(x => x.Id == anonymousSession.SessionId || x.Id == authenticatedSession.SessionId).ToListAsync();
        var anonymousRow = sessions.Single(x => x.Id == anonymousSession.SessionId);
        var authenticatedRow = sessions.Single(x => x.Id == authenticatedSession.SessionId);
        Assert.Null(anonymousRow.UserId); Assert.NotNull(anonymousRow.AnonymousViewerDigest);
        Assert.Equal(story.CreatorUserId, authenticatedRow.UserId); Assert.Null(authenticatedRow.AnonymousViewerDigest);
        Assert.Equal(2, await db.EngagementDailyViewers.CountAsync(x => x.StoryId == story.Id));
        Assert.Equal(2, (await db.StoryEngagementDaily.SingleAsync(x => x.StoryId == story.Id)).StoryUniqueViewerCount);
        var anonymousActivity = new EngagementActivityRequest(Guid.NewGuid().ToString(), 1,
            anonymousRow.ClientSessionKey, EngagementActivityType.Heartbeat, 0, 0);
        var authenticatedActivity = new EngagementActivityRequest(Guid.NewGuid().ToString(), 1,
            authenticatedRow.ClientSessionKey, EngagementActivityType.Heartbeat, 0, 0);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.ActivityAsync(authenticated, anonymousRow.Id, anonymousActivity, default));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.ActivityAsync(anonymous, authenticatedRow.Id, authenticatedActivity, default));
        Assert.Equal(0, await db.EngagementActivityFacts.CountAsync(
            x => x.SessionId == anonymousRow.Id || x.SessionId == authenticatedRow.Id));
    }

    [Fact]
    public async Task ModerationHide_StopsIngestionPreservesHistoryAndRestoreAllowsNewSessions()
    {
        var (story, episode) = await PublishedNovel();
        var viewer = new EngagementViewer(null, "moderation-" + Guid.NewGuid());
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IEngagementService>();
        var started = await service.StartAsync(viewer, new(EngagementTargetType.Episode, episode.Id,
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        await db.EngagementSessions.Where(x => x.Id == started.SessionId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastActivityAt, DateTimeOffset.UtcNow.AddSeconds(-31)));
        var blockId = await db.EpisodeContentBlocks.Where(x => x.EpisodeId == episode.Id).Select(x => x.Id).SingleAsync();
        var clientKey = await db.EngagementSessions.Where(x => x.Id == started.SessionId)
            .Select(x => x.ClientSessionKey).SingleAsync();
        await service.ActivityAsync(viewer, started.SessionId, new(Guid.NewGuid().ToString(), 1,
            clientKey, EngagementActivityType.Progress, 30, 95, blockId, false,
            ReachedPosition: 1, TotalItems: 1), default);
        var factCount = await db.EngagementActivityFacts.CountAsync(x => x.SessionId == started.SessionId);
        var activeSeconds = await db.EpisodeEngagementDaily.Where(x => x.EpisodeId == episode.Id)
            .Select(x => x.AcceptedActiveSeconds).SingleAsync();
        var storyUpdatedBeforeEngagement = story.UpdatedAt;

        var persistedEpisode = await db.Episodes.SingleAsync(x => x.Id == episode.Id);
        persistedEpisode.Hide(story.CreatorUserId, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => service.ActivityAsync(viewer, started.SessionId,
            new(Guid.NewGuid().ToString(), 2, clientKey, EngagementActivityType.Heartbeat, 1, 95,
                blockId, false, ReachedPosition: 1, TotalItems: 1), default));
        await Assert.ThrowsAsync<NotFoundException>(() => service.StartAsync(viewer,
            new(EngagementTargetType.Episode, episode.Id, Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default));
        Assert.Equal(factCount, await db.EngagementActivityFacts.CountAsync(x => x.SessionId == started.SessionId));
        Assert.Equal(activeSeconds, await db.EpisodeEngagementDaily.Where(x => x.EpisodeId == episode.Id)
            .Select(x => x.AcceptedActiveSeconds).SingleAsync());

        persistedEpisode.RestoreVisibility(story.CreatorUserId, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();
        var restored = await service.StartAsync(viewer, new(EngagementTargetType.Episode, episode.Id,
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        Assert.NotEqual(started.SessionId, restored.SessionId);
        var storyUpdatedAfterEngagement =
            await db.Stories.Where(x => x.Id == story.Id).Select(x => x.UpdatedAt).SingleAsync();
        Assert.InRange((storyUpdatedAfterEngagement - storyUpdatedBeforeEngagement).Duration(),
            TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task DatabaseFailure_RollsBackStartAndActivityAndAllowsSafeRetry()
    {
        var (story, episode) = await PublishedNovel();
        var viewer = new EngagementViewer(null, "rollback-" + Guid.NewGuid());
        var startRequest = new StartEngagementSessionRequest(EngagementTargetType.Story, story.Id,
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<IEngagementService>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION engagement_test_fail() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'forced engagement rollback'; END $$;
            CREATE TRIGGER engagement_test_fail_story BEFORE INSERT OR UPDATE ON story_engagement_daily
            FOR EACH ROW EXECUTE FUNCTION engagement_test_fail();
            """);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => service.StartAsync(viewer, startRequest, default));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER IF EXISTS engagement_test_fail_story ON story_engagement_daily;
                DROP FUNCTION IF EXISTS engagement_test_fail();
                """);
        }
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.EngagementSessions.CountAsync(x => x.StoryId == story.Id));
        Assert.Equal(0, await db.EngagementDailyViewers.CountAsync(x => x.StoryId == story.Id));
        Assert.Equal(0, await db.StoryEngagementDaily.CountAsync(x => x.StoryId == story.Id));
        Assert.NotEqual(Guid.Empty, (await service.StartAsync(viewer, startRequest, default)).SessionId);

        var episodeStart = await service.StartAsync(viewer, new(EngagementTargetType.Episode, episode.Id,
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString()), default);
        await db.EngagementSessions.Where(x => x.Id == episodeStart.SessionId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastActivityAt, DateTimeOffset.UtcNow.AddSeconds(-31)));
        var session = await db.EngagementSessions.AsNoTracking().SingleAsync(x => x.Id == episodeStart.SessionId);
        var blockId = await db.EpisodeContentBlocks.Where(x => x.EpisodeId == episode.Id).Select(x => x.Id).SingleAsync();
        var activity = new EngagementActivityRequest(Guid.NewGuid().ToString(), 1, session.ClientSessionKey,
            EngagementActivityType.Completion, 30, 100, blockId, true, ReachedPosition: 1, TotalItems: 1);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE OR REPLACE FUNCTION engagement_test_fail() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'forced engagement rollback'; END $$;
            CREATE TRIGGER engagement_test_fail_episode BEFORE UPDATE ON episode_engagement_daily
            FOR EACH ROW EXECUTE FUNCTION engagement_test_fail();
            """);
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                service.ActivityAsync(viewer, episodeStart.SessionId, activity, default));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER IF EXISTS engagement_test_fail_episode ON episode_engagement_daily;
                DROP FUNCTION IF EXISTS engagement_test_fail();
                """);
        }
        db.ChangeTracker.Clear();
        Assert.Equal(0, await db.EngagementActivityFacts.CountAsync(x => x.SessionId == episodeStart.SessionId));
        var rolledBackSession = await db.EngagementSessions.AsNoTracking().SingleAsync(x => x.Id == episodeStart.SessionId);
        Assert.Null(rolledBackSession.QualifiedAt); Assert.Null(rolledBackSession.CompletedAt);
        var episodeDaily = await db.EpisodeEngagementDaily.AsNoTracking().SingleAsync(x => x.EpisodeId == episode.Id);
        Assert.Equal(0, episodeDaily.QualifiedViews); Assert.Equal(0, episodeDaily.CompletionCount);
        var retry = await service.ActivityAsync(viewer, episodeStart.SessionId, activity, default);
        Assert.True(retry.Qualified); Assert.True(retry.Completed);
    }

    private async Task<(NovelVerse.Domain.Entities.Story Story, NovelVerse.Domain.Entities.Episode Episode)> PublishedNovel()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow; var user = new User(Guid.NewGuid(), now); user.Activate(now);
        db.Users.Add(user);
        var profile = new UserProfile(Guid.NewGuid(), user.Id, "Engagement Creator", now);
        profile.UpdateCreatorProfile("Engagement Creator", $"engagement-{Guid.NewGuid():N}", now);
        db.UserProfiles.Add(profile);
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), user.Id, "Engagement Story", $"engagement-{Guid.NewGuid():N}",
            "test", "th", StoryVisibility.Public, ContentRating.General, null, now);
        story.Publish(now); db.Stories.Add(story);
        var episode = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), story.Id, "Episode", $"episode-{Guid.NewGuid():N}", 1, 1, EpisodeVisibility.Public, null, now);
        episode.Publish(now); db.Episodes.Add(episode);
        db.EpisodeContentBlocks.Add(new EpisodeContentBlock(Guid.NewGuid(), episode.Id,
            EpisodeContentBlockType.Text, 1, "content", null, now));
        await db.SaveChangesAsync(); return (story, episode);
    }
}
