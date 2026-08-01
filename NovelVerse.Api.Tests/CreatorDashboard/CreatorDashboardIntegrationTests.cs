using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Http;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Identity.Requests;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using NovelVerse.Infrastructure.Queries;

namespace NovelVerse.Api.Tests.CreatorDashboard;

public sealed class CreatorDashboardIntegrationTests(
    PostgreSqlIdentityFixture fixture) : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task DashboardRequiresJwtAndReturnsAuthenticationProblemDetails()
    {
        using var response = await fixture.RequireFactory().CreateClient()
            .GetAsync("/api/v1/creator/dashboard");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(401, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("unauthorized", body.RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task InactiveAccountReturnsForbiddenProblemDetails()
    {
        var actor = await CreateActor(active: false, completeProfile: false);
        using var response = await actor.Client.GetAsync("/api/v1/creator/dashboard");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(403, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("forbidden", body.RootElement.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task CompleteCreatorWithNoContentGetsEmptyBoundedDashboard()
    {
        var actor = await CreateActor();
        var commandCounter = fixture.RequireFactory().Services.GetRequiredService<SqlCommandCounter>();
        commandCounter.Reset();
        using var response = await actor.Client.GetAsync("/api/v1/creator/dashboard");
        var commandsAtHeaders = commandCounter.ReaderCommands;
        var dashboard = await response.Content.ReadFromJsonAsync<CreatorDashboardResponse>(JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(dashboard);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(CreatorEligibility.Eligible, dashboard.Creator.Eligibility);
        Assert.Equal(0, dashboard.Overview.Stories.Total);
        Assert.Equal(0, dashboard.Overview.Episodes.Total);
        Assert.Empty(dashboard.Content.RecentStories);
        Assert.Empty(dashboard.Content.RecentDrafts);
        Assert.Empty(dashboard.Content.RecentEpisodes);
        Assert.Empty(dashboard.Attention.Items);
        Assert.Equal(PerformanceAvailability.NoActivity, dashboard.Performance.Availability);
        Assert.True(dashboard.Capabilities.CanCreateStory);
        Assert.True(dashboard.Capabilities.CanManageProfile);
        Assert.True(dashboard.Capabilities.CanViewPublicProfile);
        Assert.Equal(9, commandsAtHeaders);
        Assert.Equal(commandsAtHeaders, commandCounter.ReaderCommands);
    }

    [Fact]
    public async Task IncompleteProfileReturnsOnboardingCapabilitiesWithoutContentAuthority()
    {
        var actor = await CreateActor(completeProfile: false);
        using var response = await actor.Client.GetAsync("/api/v1/creator/dashboard");
        var dashboard = await response.Content.ReadFromJsonAsync<CreatorDashboardResponse>(JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(dashboard);
        Assert.Equal(CreatorEligibility.ProfileIncomplete, dashboard.Creator.Eligibility);
        Assert.False(dashboard.Capabilities.CanCreateStory);
        Assert.True(dashboard.Capabilities.CanManageProfile);
        Assert.False(dashboard.Capabilities.CanViewPublicProfile);
        Assert.Single(dashboard.Attention.Items);
        Assert.Equal(
            AttentionReasonCode.CreatorProfileIncomplete,
            dashboard.Attention.Items[0].ReasonCode);
    }

    [Fact]
    public async Task DashboardAggregatesMixedContentAndNeverLeaksAnotherCreator()
    {
        var owner = await CreateActor();
        var other = await CreateActor();
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var novel = NewStory(owner.UserId, "Owner Novel", StoryType.Novel, now);
            var comic = NewStory(owner.UserId, "Owner Comic", StoryType.Comic, now.AddMinutes(1));
            comic.Publish(now.AddMinutes(1));
            var video = NewStory(owner.UserId, "Owner Video", StoryType.Video, now.AddMinutes(2));
            video.Publish(now.AddMinutes(2));
            video.Archive(now.AddMinutes(3));
            var otherStory = NewStory(other.UserId, "Other Secret", StoryType.Novel, now.AddMinutes(4));
            db.Stories.AddRange(novel, comic, video, otherStory);

            var episode = NewEpisode(comic.Id, "Owner Episode", now.AddMinutes(2));
            episode.Publish(now.AddMinutes(2));
            var otherEpisode = NewEpisode(otherStory.Id, "Other Episode", now.AddMinutes(4));
            db.Episodes.AddRange(episode, otherEpisode);
            db.StoryBookmarks.Add(new StoryBookmark(Guid.NewGuid(), other.UserId, comic.Id, now));
            db.StoryLikes.Add(new StoryLike(Guid.NewGuid(), other.UserId, comic.Id, now));
            db.CreatorFollows.Add(new CreatorFollow(Guid.NewGuid(), other.UserId, owner.ProfileId, now));
            await db.SaveChangesAsync();
        }

        var dashboard = await owner.Client.GetFromJsonAsync<CreatorDashboardResponse>(
            "/api/v1/creator/dashboard", JsonOptions);

        Assert.NotNull(dashboard);
        Assert.Equal(3, dashboard.Overview.Stories.Total);
        Assert.Equal(1, dashboard.Overview.StoriesByType.Novel);
        Assert.Equal(1, dashboard.Overview.StoriesByType.Comic);
        Assert.Equal(1, dashboard.Overview.StoriesByType.Video);
        Assert.Equal(1, dashboard.Overview.StoriesByStatus.Draft);
        Assert.Equal(1, dashboard.Overview.StoriesByStatus.Published);
        Assert.Equal(1, dashboard.Overview.StoriesByStatus.Archived);
        Assert.Equal(1, dashboard.Overview.Episodes.Total);
        Assert.Equal(1, dashboard.Overview.BookmarkCount);
        Assert.Equal(1, dashboard.Overview.LikeCount);
        Assert.Equal(1, dashboard.Creator.FollowerCount);
        Assert.DoesNotContain(dashboard.Content.RecentStories, item => item.Title == "Other Secret");
        Assert.DoesNotContain(dashboard.Content.RecentEpisodes, item => item.Title == "Other Episode");
    }

    [Fact]
    public async Task HiddenOwnedContentRemainsVisibleAndProducesModerationAttention()
    {
        var owner = await CreateActor();
        var now = DateTimeOffset.UtcNow;
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var story = NewStory(owner.UserId, "Hidden Story", StoryType.Novel, now);
            story.Hide(owner.UserId, now);
            var episode = NewEpisode(story.Id, "Hidden Episode", now);
            episode.Hide(owner.UserId, now);
            db.Stories.Add(story);
            db.Episodes.Add(episode);
            await db.SaveChangesAsync();
        }

        var dashboard = await owner.Client.GetFromJsonAsync<CreatorDashboardResponse>(
            "/api/v1/creator/dashboard", JsonOptions);

        Assert.NotNull(dashboard);
        Assert.Equal(1, dashboard.Overview.HiddenStories);
        Assert.Equal(1, dashboard.Overview.HiddenEpisodes);
        Assert.Contains(dashboard.Content.RecentStories, item =>
            item.Title == "Hidden Story" &&
            item.ModerationVisibility == ModerationVisibility.Hidden);
        Assert.Contains(dashboard.Attention.Items, item =>
            item.ReasonCode == AttentionReasonCode.StoryHidden);
        Assert.Contains(dashboard.Attention.Items, item =>
            item.ReasonCode == AttentionReasonCode.EpisodeHidden);
        Assert.DoesNotContain(dashboard.Attention.Items, item =>
            item.Title.Contains("moderator", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SmallPerformanceCellIsSuppressedWithoutViewerIdentity()
    {
        var owner = await CreateActor();
        var viewer = await CreateActor();
        var occurredAt = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-2), TimeSpan.Zero);
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var story = NewStory(owner.UserId, "Measured Story", StoryType.Novel, occurredAt);
            story.Publish(occurredAt);
            var episode = NewEpisode(story.Id, "Measured Episode", occurredAt);
            episode.Publish(occurredAt);
            var session = new EngagementSession(
                Guid.NewGuid(),
                EngagementTargetType.Episode,
                story.Id,
                episode.Id,
                StoryType.Novel,
                "revision",
                EngagementViewerKind.Authenticated,
                viewer.UserId,
                null,
                Guid.NewGuid().ToString("N"),
                Guid.NewGuid().ToString("N"),
                Guid.NewGuid().ToString("N"),
                occurredAt,
                countedView: true);
            session.Accept(30, 0.5m, qualify: true, complete: false, occurredAt);
            var fact = new EngagementActivityFact(
                Guid.NewGuid(),
                session.Id,
                1,
                Guid.NewGuid().ToString("N"),
                Guid.NewGuid().ToString("N"),
                EngagementActivityType.Progress,
                30,
                0.5m,
                qualifiedTransition: true,
                completionTransition: false,
                occurredAt);
            db.Stories.Add(story);
            db.Episodes.Add(episode);
            db.EngagementSessions.Add(session);
            db.EngagementActivityFacts.Add(fact);
            await db.SaveChangesAsync();
        }

        using var response = await owner.Client.GetAsync("/api/v1/creator/dashboard");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var performance = json.RootElement.GetProperty("performance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("SUPPRESSED", performance.GetProperty("availability").GetString());
        Assert.Equal("SMALL_CELL", performance.GetProperty("suppression").GetProperty("reason").GetString());
        Assert.True(performance.GetProperty("qualifiedViews").GetProperty("current").GetProperty("suppressed").GetBoolean());
        Assert.Equal(JsonValueKind.Null, performance.GetProperty("qualifiedViews").GetProperty("current").GetProperty("value").ValueKind);
        var raw = json.RootElement.GetRawText();
        Assert.DoesNotContain(viewer.UserId.ToString(), raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("anonymousViewerDigest", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OpenApiDefinesParameterlessOwnerScopedDashboardAndProblemResponses()
    {
        using var document = JsonDocument.Parse(
            await fixture.RequireFactory().CreateClient().GetStringAsync("/openapi/v1.json"));
        var operation = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/creator/dashboard")
            .GetProperty("get");

        Assert.False(operation.TryGetProperty("parameters", out var parameters) &&
                     parameters.GetArrayLength() > 0);
        Assert.False(operation.TryGetProperty("requestBody", out _));
        Assert.True(operation.GetProperty("security").GetArrayLength() > 0);
        var responses = operation.GetProperty("responses");
        AssertMediaType(responses.GetProperty("200"), "application/json");
        AssertMediaType(responses.GetProperty("401"), "application/problem+json");
        AssertMediaType(responses.GetProperty("403"), "application/problem+json");
        AssertMediaType(responses.GetProperty("429"), "application/problem+json");
        AssertMediaType(responses.GetProperty("504"), "application/problem+json");
        AssertSchema(responses.GetProperty("200"), "application/json", "CreatorDashboardResponse");
        AssertSchema(responses.GetProperty("401"), "application/problem+json", "ProblemDetails");
        AssertSchema(responses.GetProperty("403"), "application/problem+json", "ProblemDetails");
        AssertSchema(responses.GetProperty("429"), "application/problem+json", "ProblemDetails");
        AssertSchema(responses.GetProperty("504"), "application/problem+json", "ProblemDetails");
        Assert.False(responses.TryGetProperty("400", out _));

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var dashboardSchema = schemas.GetProperty("CreatorDashboardResponse");
        Assert.True(dashboardSchema.GetProperty("properties").TryGetProperty("creator", out _));
        Assert.True(dashboardSchema.GetProperty("properties").TryGetProperty("overview", out _));
        Assert.True(dashboardSchema.GetProperty("properties").TryGetProperty("performance", out _));
        Assert.DoesNotContain(operation.GetRawText(), "creatorId", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(operation.GetRawText(), "userId", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            document.RootElement.GetProperty("paths").EnumerateObject(),
            path =>
                path.Name.Contains("analytics", StringComparison.OrdinalIgnoreCase) ||
                path.Name.Contains("viewer", StringComparison.OrdinalIgnoreCase) ||
                path.Name.Contains("likers", StringComparison.OrdinalIgnoreCase) ||
                path.Name.Contains("followers", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CompleteDashboardUsesExactlyNineBoundedDatabaseCommands()
    {
        var actor = await CreateActor();
        string connectionString;
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
            connectionString = scope.ServiceProvider
                .GetRequiredService<NovelVerseDbContext>()
                .Database.GetConnectionString()!;

        var counter = new CommandCounter();
        var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(counter)
            .Options;
        await using var db = new NovelVerseDbContext(options);
        var handler = new GetCreatorDashboardQueryHandler(
            new CreatorDashboardReadStore(db),
            TimeProvider.System);

        var result = await handler.HandleAsync(
            new GetCreatorDashboardQuery(actor.UserId),
            CancellationToken.None);

        Assert.Equal(CreatorEligibility.Eligible, result.Creator.Eligibility);
        Assert.Equal(9, counter.ReaderCommands);

        await using (var seedScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var now = DateTimeOffset.UtcNow.AddDays(-1);
            for (var index = 0; index < 25; index++)
            {
                var story = NewStory(
                    actor.UserId,
                    $"Volume Story {index:00}",
                    (StoryType)(index % 3),
                    now.AddMinutes(index));
                var episode = NewEpisode(
                    story.Id,
                    $"Volume Episode {index:00}",
                    now.AddMinutes(index));
                seedDb.Stories.Add(story);
                seedDb.Episodes.Add(episode);
            }
            await seedDb.SaveChangesAsync();
        }

        var volumeCounter = new CommandCounter();
        var volumeOptions = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(volumeCounter)
            .Options;
        await using var volumeDb = new NovelVerseDbContext(volumeOptions);
        _ = await new GetCreatorDashboardQueryHandler(
                new CreatorDashboardReadStore(volumeDb),
                TimeProvider.System)
            .HandleAsync(new GetCreatorDashboardQuery(actor.UserId), default);
        Assert.Equal(9, volumeCounter.ReaderCommands);
    }

    [Fact]
    public async Task DashboardReadLimitReturnsProblemDetailsAndRetryAfter()
    {
        var actor = await CreateActor(completeProfile: false);
        var otherActor = await CreateActor(completeProfile: false);
        var commandCounter = fixture.RequireFactory().Services.GetRequiredService<SqlCommandCounter>();
        commandCounter.Reset();
        for (var attempt = 0; attempt < 30; attempt++)
            Assert.Equal(
                HttpStatusCode.OK,
                (await actor.Client.GetAsync("/api/v1/creator/dashboard")).StatusCode);

        var beforeRejection = commandCounter.ReaderCommands;
        using var rejected = await actor.Client.GetAsync("/api/v1/creator/dashboard");
        var rejectedBody = await rejected.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        Assert.True(rejected.Headers.TryGetValues("Retry-After", out var retryAfter));
        Assert.True(int.Parse(Assert.Single(retryAfter)) > 0);
        Assert.Equal(beforeRejection, commandCounter.ReaderCommands);
        using var body = JsonDocument.Parse(rejectedBody);
        Assert.Equal(429, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(
            "rate_limit_exceeded",
            body.RootElement.GetProperty("errorCode").GetString());
        Assert.DoesNotContain("performance", rejectedBody, StringComparison.OrdinalIgnoreCase);

        using var unaffected = await otherActor.Client.GetAsync("/api/v1/creator/dashboard");
        Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);
        Assert.NotEqual(actor.UserId, otherActor.UserId);
    }

    [Fact]
    public async Task BoundedTimeoutCancelsQueryAndReturnsProblemDetailsWithoutPartialPayload()
    {
        var actor = await CreateActor();
        var blockingStore = new BlockingDashboardStore();
        await using var factory = fixture.RequireFactory().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICreatorDashboardReadStore>();
                services.AddSingleton<ICreatorDashboardReadStore>(blockingStore);
                services.Configure<RequestTimeoutOptions>(options =>
                    options.Policies["creator-dashboard"] = new RequestTimeoutPolicy
                    {
                        Timeout = TimeSpan.FromMilliseconds(50),
                        TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
                        WriteTimeoutResponse = context =>
                        {
                            context.Response.ContentType = "application/problem+json";
                            return context.Response.WriteAsync(
                                """{"status":504,"title":"Request timed out","errorCode":"request_timeout"}""");
                        }
                    });
            }));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            actor.Client.DefaultRequestHeaders.Authorization;

        using var response = await client.GetAsync("/api/v1/creator/dashboard");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(blockingStore.CancellationObserved);
        Assert.Contains("\"status\":504", body, StringComparison.Ordinal);
        Assert.Contains("request_timeout", body, StringComparison.Ordinal);
        Assert.DoesNotContain("performance", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("content", body, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<Actor> CreateActor(
        bool active = true,
        bool completeProfile = true)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var signIn = await scope.ServiceProvider.GetRequiredService<IUserService>()
            .DevelopmentSocialSignInAsync(
                new DevelopmentSocialSignInRequest(
                    SocialProvider.Google,
                    Guid.NewGuid().ToString("N"),
                    $"{Guid.NewGuid():N}@dashboard.test",
                    "Dashboard Creator"),
                default);
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var user = await db.Users.SingleAsync(item => item.Id == signIn.User.Id);
        if (active)
            user.Activate(DateTimeOffset.UtcNow);
        var profile = await db.UserProfiles.SingleAsync(item => item.UserId == user.Id);
        if (completeProfile)
            profile.UpdateCreatorProfile(
                "Dashboard Creator",
                $"dashboard-{Guid.NewGuid():N}",
                DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();

        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", signIn.Tokens.AccessToken);
        return new Actor(client, user.Id, profile.Id);
    }

    private static NovelVerse.Domain.Entities.Story NewStory(
        Guid ownerId,
        string title,
        StoryType storyType,
        DateTimeOffset now) =>
        new(
            Guid.NewGuid(),
            ownerId,
            title,
            $"story-{Guid.NewGuid():N}",
            "Dashboard test",
            "en",
            StoryVisibility.Public,
            ContentRating.General,
            null,
            now,
            storyType);

    private static NovelVerse.Domain.Entities.Episode NewEpisode(Guid storyId, string title, DateTimeOffset now) =>
        new(
            Guid.NewGuid(),
            storyId,
            title,
            $"episode-{Guid.NewGuid():N}",
            1,
            1,
            EpisodeVisibility.Public,
            null,
            now);

    private static void AssertMediaType(JsonElement response, string expected)
    {
        var mediaTypes = response.GetProperty("content")
            .EnumerateObject()
            .Select(item => item.Name)
            .ToArray();
        Assert.Equal([expected], mediaTypes);
    }

    private static void AssertSchema(
        JsonElement response,
        string mediaType,
        string expectedSchema)
    {
        var reference = response
            .GetProperty("content")
            .GetProperty(mediaType)
            .GetProperty("schema")
            .GetProperty("$ref")
            .GetString();
        Assert.EndsWith($"/{expectedSchema}", reference, StringComparison.Ordinal);
    }

    private sealed record Actor(HttpClient Client, Guid UserId, Guid ProfileId);

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int ReaderCommands { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            ReaderCommands++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class BlockingDashboardStore : ICreatorDashboardReadStore
    {
        public bool CancellationObserved { get; private set; }

        public async Task<CreatorIdentityProjection?> GetIdentityAsync(
            Guid currentUserId,
            CancellationToken ct)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return null;
            }
            catch (OperationCanceledException)
            {
                CancellationObserved = true;
                throw;
            }
        }

        public Task<IReadOnlyList<StoryCountProjection>> GetStoryCountsAsync(Guid currentUserId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<EpisodeCountProjection>> GetEpisodeCountsAsync(Guid currentUserId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<RecentStoryItem>> GetRecentStoriesAsync(Guid currentUserId, bool draftsOnly, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<RecentEpisodeItem>> GetRecentEpisodesAsync(Guid currentUserId, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<AttentionProjection>> GetAttentionAsync(Guid currentUserId, int limit, CancellationToken ct) => throw new NotSupportedException();
        public Task<PerformanceSessionProjection> GetPerformanceSessionsAsync(Guid currentUserId, DateTimeOffset previousStart, DateTimeOffset currentStart, DateTimeOffset currentEnd, CancellationToken ct) => throw new NotSupportedException();
        public Task<PerformanceActiveSecondsProjection> GetPerformanceActiveSecondsAsync(Guid currentUserId, DateTimeOffset previousStart, DateTimeOffset currentStart, DateTimeOffset currentEnd, CancellationToken ct) => throw new NotSupportedException();
    }
}
