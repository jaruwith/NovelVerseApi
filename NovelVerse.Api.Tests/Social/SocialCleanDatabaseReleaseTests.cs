using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Application.Features.ReaderNavigation;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure;
using NovelVerse.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit.Abstractions;

namespace NovelVerse.Api.Tests.Social;

public sealed class SocialCleanDatabaseReleaseTests(ITestOutputHelper output)
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task EmptyDatabaseSupportsReleaseApiSocialLifecycleAndModerationRetention()
    {
        var runId = Guid.NewGuid().ToString("N")[..10];
        var repositoryRoot = FindRepositoryRoot();
        var apiProject = Path.Combine(repositoryRoot, "NovelVerse.Api", "NovelVerse.Api.csproj");
        var apiAssembly = Path.Combine(repositoryRoot, "NovelVerse.Api", "bin", "Release", "net10.0", "NovelVerse.Api.dll");
        var smokeScript = Path.Combine(repositoryRoot, "scripts", "smoke-local-vertical-slice.ps1");
        Assert.True(File.Exists(apiProject), $"API project was not found: {apiProject}");
        Assert.True(File.Exists(apiAssembly), $"Release API assembly was not found: {apiAssembly}");
        Assert.True(File.Exists(smokeScript), $"API smoke script was not found: {smokeScript}");

        output.WriteLine($"API project: {apiProject}");
        output.WriteLine($"Release API assembly: {apiAssembly}");
        output.WriteLine($"Smoke script: {smokeScript}");

        await using var postgres = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase($"novelverse_social_clean_{runId}")
            .WithUsername("novelverse_clean")
            .WithPassword($"clean-proof-{Guid.NewGuid():N}")
            .Build();

        Process? api = null;
        Task<string>? apiStdout = null;
        Task<string>? apiStderr = null;
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"novelverse-social-clean-{runId}");
        Directory.CreateDirectory(temporaryRoot);

        try
        {
            await postgres.StartAsync();
            output.WriteLine($"Disposable PostgreSQL container: {postgres.Name}");
            output.WriteLine($"Disposable database: novelverse_social_clean_{runId} (credentials masked)");

            await AssertDatabaseIsEmpty(postgres.GetConnectionString());

            var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
                .UseNpgsql(postgres.GetConnectionString())
                .Options;
            var migrationTimer = Stopwatch.StartNew();
            await using (var migrationDb = new NovelVerseDbContext(options))
            {
                await migrationDb.Database.MigrateAsync();
                var applied = (await migrationDb.Database.GetAppliedMigrationsAsync()).ToArray();
                var pending = (await migrationDb.Database.GetPendingMigrationsAsync()).ToArray();
                migrationTimer.Stop();

                Assert.Equal(18, applied.Length);
                Assert.Equal("20260804090851_NotificationsA1MarkAllPerformance", applied[^1]);
                Assert.Equal(1, applied.Count(x => x == "20260801155124_AddReaderNavigationAdjacencyIndex"));
                Assert.Empty(pending);
                var downgrade = await Assert.ThrowsAsync<PostgresException>(() => migrationDb
                    .GetService<IMigrator>()
                    .MigrateAsync("20260803062224_AddCommunityModerationPrivacyClosure"));
                Assert.Equal(PostgresErrorCodes.RaiseException, downgrade.SqlState);
                Assert.Equal(16, (await migrationDb.Database.GetAppliedMigrationsAsync()).Count());
                await migrationDb.Database.MigrateAsync();
                Assert.Equal(18, (await migrationDb.Database.GetAppliedMigrationsAsync()).Count());
                output.WriteLine($"Migrations: {applied.Length}; final: {applied[^1]}; duration: {migrationTimer.Elapsed}");
            }

            await AssertSocialSchema(postgres.GetConnectionString());
            output.WriteLine("Schema: social tables, primary keys, restrictive foreign keys, unique/count/privacy indexes, and absence of counter columns verified.");

            var port = ReserveLoopbackPort();
            var baseAddress = new Uri($"http://127.0.0.1:{port}");
            var startInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = Path.GetDirectoryName(apiAssembly)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add(apiAssembly);
            startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
            startInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";
            startInfo.Environment["ASPNETCORE_URLS"] = baseAddress.ToString().TrimEnd('/');
            startInfo.Environment["ConnectionStrings__NovelVerse"] = postgres.GetConnectionString();
            startInfo.Environment["Jwt__Issuer"] = "NovelVerse.Api";
            startInfo.Environment["Jwt__Audience"] = "NovelVerse.Client";
            startInfo.Environment["Jwt__SigningKey"] = $"clean-database-release-proof-{Guid.NewGuid():N}";
            startInfo.Environment["MediaStorage__LocalRoot"] = Path.Combine(temporaryRoot, "media");
            startInfo.Environment["Logging__EventLog__LogLevel__Default"] = "None";

            api = Process.Start(startInfo) ?? throw new InvalidOperationException("Release API process did not start.");
            apiStdout = api.StandardOutput.ReadToEndAsync();
            apiStderr = api.StandardError.ReadToEndAsync();
            output.WriteLine($"Startup command: dotnet \"{apiAssembly}\"");
            output.WriteLine($"Release API PID: {api.Id}; URL: {baseAddress}; environment: Development");
            output.WriteLine($"Database host: disposable Testcontainers PostgreSQL; database: novelverse_social_clean_{runId}");

            using var client = new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(15) };
            await AssertStableHealth(client, api);
            output.WriteLine("Health: 5 consecutive HTTP 200 responses across the bounded readiness window.");
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
            await RunSmokeScript(repositoryRoot, smokeScript, baseAddress, api);

            var creator = await CreateActivatedUser(client, runId, "creator-a", "Clean Proof Creator A");
            var ordinaryUser = await CreateActivatedUser(client, runId, "user-b", "Clean Proof User B");
            var communityUser = await CreateActivatedUser(client, runId, "community-user", "Clean Proof Community User");
            var moderator = await CreateActivatedUser(client, runId, "moderator", "Clean Proof Moderator");
            await SetModeratorRole(client, moderator.UserId);
            moderator = await SignIn(client, moderator.ProviderSubject, moderator.Email, moderator.DisplayName);

            var story = await CreatePublishedStory(client, creator, runId);
            await AssertCommunityFoundation(
                client, communityUser, creator, moderator, story, postgres.GetConnectionString());
            var creatorProfileId = await Scalar<Guid>(
                postgres.GetConnectionString(),
                """SELECT "id" FROM "user_profiles" WHERE "user_id" = @userId""",
                new NpgsqlParameter("userId", creator.UserId));

            var originalStoryUpdatedAt = await Scalar<DateTimeOffset>(
                postgres.GetConnectionString(),
                """SELECT "updated_at" FROM "stories" WHERE "id" = @storyId""",
                new NpgsqlParameter("storyId", story.StoryId));
            var engagementBefore = await EngagementRowCount(postgres.GetConnectionString());
            var moderationBefore = await Scalar<long>(postgres.GetConnectionString(), "SELECT count(*) FROM moderation_audits");

            await AssertLikeLifecycle(client, ordinaryUser, story.StoryId, postgres.GetConnectionString());
            await AssertFollowLifecycle(
                client,
                ordinaryUser,
                creator.CreatorSlug,
                creatorProfileId,
                postgres.GetConnectionString());
            await AssertSelfFollow(client, creator, creatorProfileId, postgres.GetConnectionString());

            Assert.Equal(originalStoryUpdatedAt, await Scalar<DateTimeOffset>(
                postgres.GetConnectionString(),
                """SELECT "updated_at" FROM "stories" WHERE "id" = @storyId""",
                new NpgsqlParameter("storyId", story.StoryId)));
            Assert.Equal(engagementBefore, await EngagementRowCount(postgres.GetConnectionString()));
            Assert.Equal(moderationBefore, await Scalar<long>(postgres.GetConnectionString(), "SELECT count(*) FROM moderation_audits"));

            await AssertModerationRetention(
                client,
                ordinaryUser,
                moderator,
                creator,
                story,
                creatorProfileId,
                postgres.GetConnectionString());
            await AssertCreatorDashboardProof(
                client,
                creator,
                ordinaryUser,
                story,
                creatorProfileId,
                postgres.GetConnectionString());
            await AssertReaderNavigationProof(
                client,
                creator,
                story,
                postgres.GetConnectionString());
            await AssertReaderStateConsistencyProof(
                client,
                ordinaryUser,
                story,
                postgres.GetConnectionString());
            await AssertPrivacyCleanupAndDeletionOrdering(
                client,
                runId,
                ordinaryUser,
                creator,
                story,
                creatorProfileId,
                postgres.GetConnectionString());

            Assert.False(api.HasExited);
            output.WriteLine("Release API social lifecycle, self-follow, moderation retention, privacy cleanup, and side-effect assertions passed.");
        }
        catch
        {
            if (api is not null)
            {
                output.WriteLine($"API exited: {api.HasExited}; exit code: {(api.HasExited ? api.ExitCode : null)}");
                if (api.HasExited && apiStdout is not null)
                    output.WriteLine($"API stdout:{Environment.NewLine}{await apiStdout}");
                if (api.HasExited && apiStderr is not null)
                    output.WriteLine($"API stderr:{Environment.NewLine}{await apiStderr}");
            }

            throw;
        }
        finally
        {
            if (api is not null)
                await StopProcess(api);
            if (apiStdout is not null)
                _ = await apiStdout.WaitAsync(TimeSpan.FromSeconds(10));
            if (apiStderr is not null)
                _ = await apiStderr.WaitAsync(TimeSpan.FromSeconds(10));

            if (Directory.Exists(temporaryRoot))
                Directory.Delete(temporaryRoot, recursive: true);
        }

        Assert.True(api?.HasExited);
        output.WriteLine("Release API exited and disposable proof resources were released.");
    }

    private async Task AssertReaderNavigationProof(
        HttpClient client,
        TestUser creator,
        TestStory story,
        string connectionString)
    {
        var existing = await QuerySingle(
            connectionString,
            "SELECT id, slug FROM episodes WHERE story_id = @storyId AND deleted_at IS NULL",
            reader => (Id: reader.GetGuid(0), Slug: reader.GetString(1)),
            new NpgsqlParameter("storyId", story.StoryId));
        var middleId = Guid.NewGuid();
        var lastId = Guid.NewGuid();
        var unlistedId = Guid.NewGuid();
        var hiddenId = Guid.NewGuid();
        var draftId = Guid.NewGuid();
        await Execute(
            connectionString,
            """
            UPDATE episodes SET sort_order = 10, episode_number = 1 WHERE id = @existingId;
            INSERT INTO episodes
              (id, story_id, title, slug, episode_number, sort_order, status, visibility,
               published_at, created_at, updated_at, moderation_visibility, moderation_version, word_count)
            VALUES
              (@middleId, @storyId, 'Navigation middle', 'navigation-middle', 2, 20,
               'Published', 'Public', NOW(), NOW(), NOW(), 'Visible', 0, 0),
              (@lastId, @storyId, 'Navigation last', 'navigation-last', 3, 30,
               'Published', 'Public', NOW(), NOW(), NOW(), 'Visible', 0, 0),
              (@unlistedId, @storyId, 'Navigation direct', 'navigation-direct', 4, 40,
               'Published', 'Unlisted', NOW(), NOW(), NOW(), 'Visible', 0, 0),
              (@hiddenId, @storyId, 'Navigation hidden', 'navigation-hidden', 5, 50,
               'Published', 'Public', NOW(), NOW(), NOW(), 'Hidden', 0, 0),
              (@draftId, @storyId, 'Navigation draft', 'navigation-draft', 6, 60,
               'Draft', 'Public', NULL, NOW(), NOW(), 'Visible', 0, 0);
            """,
            new NpgsqlParameter("existingId", existing.Id),
            new NpgsqlParameter("middleId", middleId),
            new NpgsqlParameter("lastId", lastId),
            new NpgsqlParameter("unlistedId", unlistedId),
            new NpgsqlParameter("hiddenId", hiddenId),
            new NpgsqlParameter("draftId", draftId),
            new NpgsqlParameter("storyId", story.StoryId));

        client.DefaultRequestHeaders.Authorization = null;
        var root = $"/api/v1/stories/{Uri.EscapeDataString(creator.CreatorSlug)}/{Uri.EscapeDataString(story.StorySlug)}/episodes";
        var first = await GetNavigation(existing.Slug);
        var middle = await GetNavigation("navigation-middle");
        var last = await GetNavigation("navigation-last");
        var unlisted = await GetNavigation("navigation-direct");
        Assert.Null(first.PreviousEpisode);
        Assert.Equal("navigation-middle", first.NextEpisode!.Slug);
        Assert.Equal(existing.Slug, middle.PreviousEpisode!.Slug);
        Assert.Equal("navigation-last", middle.NextEpisode!.Slug);
        Assert.Equal("navigation-middle", last.PreviousEpisode!.Slug);
        Assert.Null(last.NextEpisode);
        Assert.Equal(EpisodeVisibility.Unlisted, unlisted.CurrentEpisode.Visibility);
        Assert.Null(unlisted.PreviousEpisode);
        Assert.Null(unlisted.NextEpisode);
        foreach (var concealed in new[] { "navigation-hidden", "navigation-draft", "missing" })
        {
            using var response = await client.GetAsync($"{root}/{concealed}/navigation");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        output.WriteLine(
            "Reader navigation: Release API first/middle/last, UNLISTED direct-only, " +
            "generic concealment, and no-store assertions passed.");

        async Task<CreatorEpisodeNavigationResponse> GetNavigation(string slug)
        {
            using var response = await client.GetAsync($"{root}/{Uri.EscapeDataString(slug)}/navigation");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
            return (await response.Content.ReadFromJsonAsync<CreatorEpisodeNavigationResponse>(ApiJson))!;
        }
    }

    private async Task AssertReaderStateConsistencyProof(
        HttpClient client,
        TestUser reader,
        TestStory story,
        string connectionString)
    {
        var episodeId = await Scalar<Guid>(connectionString,
            """SELECT id FROM episodes WHERE story_id = @storyId AND status = 'Published' AND deleted_at IS NULL ORDER BY sort_order, episode_number, id LIMIT 1""",
            new NpgsqlParameter("storyId", story.StoryId));
        Authorize(client, reader.AccessToken);
        using var write = await client.PutAsJsonAsync("/api/v1/me/reading-progress", new
        {
            storyId = story.StoryId,
            episodeId
        });
        Assert.Equal(HttpStatusCode.OK, write.StatusCode);

        using var page = await client.GetAsync("/api/v1/me/reading-progress?page=1&pageSize=20");
        using var perStory = await client.GetAsync($"/api/v1/me/reading-progress/{story.StoryId}");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(HttpStatusCode.OK, perStory.StatusCode);
        Assert.True(page.Headers.CacheControl?.Private);
        Assert.True(page.Headers.CacheControl?.NoStore);
        Assert.True(perStory.Headers.CacheControl?.Private);
        Assert.True(perStory.Headers.CacheControl?.NoStore);

        await Execute(connectionString,
            """UPDATE episodes SET moderation_visibility = 'Hidden' WHERE id = @episodeId""",
            new NpgsqlParameter("episodeId", episodeId));
        using var concealedPage = await client.GetAsync("/api/v1/me/reading-progress?page=1&pageSize=20");
        using var concealedStory = await client.GetAsync($"/api/v1/me/reading-progress/{story.StoryId}");
        Assert.Equal(HttpStatusCode.OK, concealedPage.StatusCode);
        using var body = JsonDocument.Parse(await concealedPage.Content.ReadAsStringAsync());
        Assert.Empty(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, concealedStory.StatusCode);
        await Execute(connectionString,
            """UPDATE episodes SET moderation_visibility = 'Visible' WHERE id = @episodeId""",
            new NpgsqlParameter("episodeId", episodeId));
        await Execute(connectionString,
            """DELETE FROM reading_progress WHERE user_id = @readerId AND story_id = @storyId""",
            new NpgsqlParameter("readerId", reader.UserId),
            new NpgsqlParameter("storyId", story.StoryId));
        output.WriteLine("Reader State: private/no-store and paged/per-Story eligibility parity passed.");
    }

    private static async Task AssertCreatorDashboardProof(
        HttpClient client,
        TestUser creator,
        TestUser otherCreator,
        TestStory existingStory,
        Guid creatorProfileId,
        string connectionString)
    {
        var options = new DbContextOptionsBuilder<NovelVerseDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        var now = DateTimeOffset.UtcNow;
        var today = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var currentStart = today.AddDays(-7);
        var previousStart = today.AddDays(-14);
        Guid existingEpisodeId;
        var viewerIds = new List<Guid>();

        await using (var db = new NovelVerseDbContext(options))
        {
            existingEpisodeId = await db.Episodes
                .Where(x => x.StoryId == existingStory.StoryId)
                .Select(x => x.Id)
                .SingleAsync();

            for (var index = 0; index < 5; index++)
            {
                var viewer = new User(Guid.NewGuid(), previousStart.AddDays(-1));
                viewer.Activate(previousStart.AddDays(-1));
                db.Users.Add(viewer);
                viewerIds.Add(viewer.Id);
            }

            var hiddenComic = DashboardContent(
                db, creator.UserId, StoryType.Comic, "Dashboard hidden comic",
                currentStart.AddDays(-30));
            hiddenComic.Story.Hide(creator.UserId, currentStart.AddDays(-2));
            hiddenComic.Episode.Hide(creator.UserId, currentStart.AddDays(-2));

            var archivedVideo = DashboardContent(
                db, creator.UserId, StoryType.Video, "Dashboard archived video",
                currentStart.AddDays(-40));
            archivedVideo.Story.Archive(currentStart.AddDays(-3));
            archivedVideo.Episode.Archive(currentStart.AddDays(-3));

            var draft = new NovelVerse.Domain.Entities.Story(
                Guid.NewGuid(), creator.UserId, "Dashboard draft", $"dashboard-draft-{Guid.NewGuid():N}",
                "Clean database dashboard draft", "en", StoryVisibility.Unlisted,
                ContentRating.General, null, currentStart.AddDays(-1), StoryType.Novel);
            db.Stories.Add(draft);

            var deleted = DashboardContent(
                db, creator.UserId, StoryType.Novel, "Dashboard deleted secret",
                currentStart.AddDays(-50));
            deleted.Story.Delete(currentStart.AddDays(-1));
            deleted.Episode.Delete(currentStart.AddDays(-1));

            if (!await db.StoryBookmarks.AnyAsync(x =>
                    x.UserId == viewerIds[1] &&
                    x.StoryId == existingStory.StoryId))
            {
                db.StoryBookmarks.Add(new StoryBookmark(
                    Guid.NewGuid(), viewerIds[1], existingStory.StoryId, now));
            }

            for (var index = 0; index < 5; index++)
                AddDashboardSession(
                    db, existingStory.StoryId, existingEpisodeId, viewerIds[index],
                    previousStart.AddHours(index), seconds: 20);
            for (var index = 0; index < 4; index++)
                AddDashboardSession(
                    db, existingStory.StoryId, existingEpisodeId, viewerIds[index],
                    currentStart.AddHours(index), seconds: 10);
            await db.SaveChangesAsync();
        }

        Authorize(client, creator.AccessToken);
        using (var suppressed = await client.GetAsync("/api/v1/creator/dashboard"))
        {
            Assert.Equal(HttpStatusCode.OK, suppressed.StatusCode);
            Assert.Contains("private", suppressed.Headers.CacheControl?.ToString());
            Assert.Contains("no-store", suppressed.Headers.CacheControl?.ToString());
            using var json = JsonDocument.Parse(await suppressed.Content.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.Equal(
                PerformanceAvailability.Suppressed.ToString(),
                root.GetProperty("performance").GetProperty("availability").GetString(),
                ignoreCase: true);
            Assert.Equal(
                JsonValueKind.Null,
                root.GetProperty("performance")
                    .GetProperty("qualifiedViews")
                    .GetProperty("current")
                    .GetProperty("value")
                    .ValueKind);
            var raw = root.GetRawText();
            Assert.Contains("Dashboard hidden comic", raw, StringComparison.Ordinal);
            Assert.Contains("Dashboard archived video", raw, StringComparison.Ordinal);
            Assert.Contains("Dashboard draft", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Dashboard deleted secret", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("moderatedByUserId", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("moderator", raw, StringComparison.OrdinalIgnoreCase);
        }

        await using (var db = new NovelVerseDbContext(options))
        {
            AddDashboardSession(
                db, existingStory.StoryId, existingEpisodeId, viewerIds[4],
                currentStart.AddHours(4), seconds: 10);
            await db.SaveChangesAsync();
        }

        Authorize(client, creator.AccessToken);
        using (var available = await client.GetAsync("/api/v1/creator/dashboard"))
        {
            Assert.Equal(HttpStatusCode.OK, available.StatusCode);
            using var json = JsonDocument.Parse(await available.Content.ReadAsStringAsync());
            var performance = json.RootElement.GetProperty("performance");
            Assert.Equal(
                PerformanceAvailability.Available.ToString(),
                performance.GetProperty("availability").GetString(),
                ignoreCase: true);
            Assert.Equal(
                5,
                performance.GetProperty("qualifiedViews")
                    .GetProperty("current")
                    .GetProperty("value")
                    .GetInt64());
            Assert.Equal(
                5,
                performance.GetProperty("uniqueViewers")
                    .GetProperty("current")
                    .GetProperty("value")
                    .GetInt64());
            Assert.Equal(
                50,
                performance.GetProperty("activeReadSeconds")
                    .GetProperty("current")
                    .GetProperty("value")
                    .GetInt64());
            var overview = json.RootElement.GetProperty("overview");
            Assert.True(overview.GetProperty("likeCount").GetInt64() >= 1);
            Assert.True(overview.GetProperty("bookmarkCount").GetInt64() >= 1);
            Assert.True(
                json.RootElement.GetProperty("creator")
                    .GetProperty("followerCount")
                    .GetInt64() >= 1);
        }

        Authorize(client, otherCreator.AccessToken);
        using (var isolated = await client.GetAsync("/api/v1/creator/dashboard"))
        {
            Assert.Equal(HttpStatusCode.OK, isolated.StatusCode);
            var raw = await isolated.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(raw);
            Assert.Equal(
                0,
                json.RootElement.GetProperty("overview")
                    .GetProperty("stories")
                    .GetProperty("total")
                    .GetInt64());
            Assert.DoesNotContain("Dashboard hidden comic", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Dashboard archived video", raw, StringComparison.Ordinal);
        }

        Authorize(client, creator.AccessToken);
        for (var request = 3; request <= 30; request++)
            Assert.Equal(
                HttpStatusCode.OK,
                (await client.GetAsync("/api/v1/creator/dashboard")).StatusCode);
        using (var limited = await client.GetAsync("/api/v1/creator/dashboard"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
            Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
            Assert.DoesNotContain(
                "Dashboard hidden comic",
                await limited.Content.ReadAsStringAsync(),
                StringComparison.Ordinal);
        }

        Authorize(client, otherCreator.AccessToken);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.GetAsync("/api/v1/creator/dashboard")).StatusCode);
    }

    private static (
        NovelVerse.Domain.Entities.Story Story,
        NovelVerse.Domain.Entities.Episode Episode) DashboardContent(
        NovelVerseDbContext db,
        Guid ownerId,
        StoryType type,
        string title,
        DateTimeOffset createdAt)
    {
        var story = new NovelVerse.Domain.Entities.Story(
            Guid.NewGuid(), ownerId, title, $"dashboard-{Guid.NewGuid():N}",
            "Clean database dashboard proof", "en", StoryVisibility.Public,
            ContentRating.General, null, createdAt, type);
        story.Publish(createdAt);
        var episode = new NovelVerse.Domain.Entities.Episode(
            Guid.NewGuid(), story.Id, $"{title} episode", $"dashboard-{Guid.NewGuid():N}",
            1, 1, EpisodeVisibility.Public, null, createdAt);
        episode.Publish(createdAt);
        db.Stories.Add(story);
        db.Episodes.Add(episode);
        return (story, episode);
    }

    private static void AddDashboardSession(
        NovelVerseDbContext db,
        Guid storyId,
        Guid episodeId,
        Guid viewerId,
        DateTimeOffset occurredAt,
        int seconds)
    {
        var session = new EngagementSession(
            Guid.NewGuid(), EngagementTargetType.Episode, storyId, episodeId,
            StoryType.Novel, "dashboard-clean-proof", EngagementViewerKind.Authenticated,
            viewerId, null, Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"), occurredAt, countedView: true);
        session.Accept(seconds, 0.5m, qualify: true, complete: false, occurredAt);
        db.EngagementSessions.Add(session);
        db.EngagementActivityFacts.Add(new EngagementActivityFact(
            Guid.NewGuid(), session.Id, 1, Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"), EngagementActivityType.Progress,
            seconds, 0.5m, qualifiedTransition: true,
            completionTransition: false, occurredAt));
    }

    private static async Task AssertDatabaseIsEmpty(string connectionString)
    {
        Assert.Equal(0L, await Scalar<long>(
            connectionString,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'"));
        Assert.True(await Scalar<bool>(
            connectionString,
            """SELECT to_regclass('public."__EFMigrationsHistory"') IS NULL"""));
    }

    private static async Task AssertSocialSchema(string connectionString)
    {
        Assert.True(await TableExists(connectionString, "story_likes"));
        Assert.True(await TableExists(connectionString, "creator_follows"));
        Assert.True(await ConstraintExists(connectionString, "story_likes", "PK_story_likes", "p"));
        Assert.True(await ConstraintExists(connectionString, "creator_follows", "PK_creator_follows", "p"));

        foreach (var constraint in new[]
        {
            ("story_likes", "FK_story_likes_stories_StoryId"),
            ("story_likes", "FK_story_likes_users_UserId"),
            ("creator_follows", "FK_creator_follows_user_profiles_CreatorProfileId"),
            ("creator_follows", "FK_creator_follows_users_FollowerUserId")
        })
        {
            Assert.True(await ForeignKeyIsRestrictive(connectionString, constraint.Item1, constraint.Item2));
        }

        Assert.True(await IndexMatches(connectionString, "story_likes", "IX_story_likes_UserId_StoryId", unique: true));
        Assert.True(await IndexMatches(connectionString, "story_likes", "IX_story_likes_StoryId", unique: false));
        Assert.True(await IndexMatches(connectionString, "creator_follows", "IX_creator_follows_FollowerUserId_CreatorProfileId", unique: true));
        Assert.True(await IndexMatches(connectionString, "creator_follows", "IX_creator_follows_CreatorProfileId", unique: false));
        Assert.True(await IndexMatches(connectionString, "creator_follows", "IX_creator_follows_FollowerUserId", unique: false));

        Assert.False(await ColumnExists(connectionString, "stories", "like_count"));
        Assert.False(await ColumnExists(connectionString, "user_profiles", "follower_count"));
        Assert.False(await Scalar<bool>(
            connectionString,
            "SELECT EXISTS (SELECT 1 FROM pg_constraint c JOIN pg_class t ON t.oid = c.conrelid WHERE t.relname = 'creator_follows' AND c.contype = 'c' AND pg_get_constraintdef(c.oid) ILIKE '%FollowerUserId%CreatorProfileId%')"));
    }

    private static async Task AssertLikeLifecycle(
        HttpClient client,
        TestUser actor,
        Guid storyId,
        string connectionString)
    {
        Authorize(client, actor.AccessToken);
        Assert.False(await ReadState(client, $"/api/v1/social/stories/{storyId}/like-state"));
        Assert.Equal(0L, await RelationshipCount(connectionString, "story_likes", "UserId", actor.UserId, "StoryId", storyId));

        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/stories/{storyId}/like"));
        Assert.Equal(1L, await RelationshipCount(connectionString, "story_likes", "UserId", actor.UserId, "StoryId", storyId));
        Assert.Equal(1L, await Scalar<long>(connectionString, """SELECT count(*) FROM "story_likes" WHERE "StoryId" = @targetId""", new NpgsqlParameter("targetId", storyId)));
        Assert.True(await ReadState(client, $"/api/v1/social/stories/{storyId}/like-state"));

        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/stories/{storyId}/like"));
        Assert.Equal(1L, await RelationshipCount(connectionString, "story_likes", "UserId", actor.UserId, "StoryId", storyId));

        Assert.False(await Mutate(client, HttpMethod.Delete, $"/api/v1/stories/{storyId}/like"));
        Assert.Equal(0L, await RelationshipCount(connectionString, "story_likes", "UserId", actor.UserId, "StoryId", storyId));
        Assert.False(await ReadState(client, $"/api/v1/social/stories/{storyId}/like-state"));

        Assert.False(await Mutate(client, HttpMethod.Delete, $"/api/v1/stories/{storyId}/like"));
        Assert.Equal(0L, await Scalar<long>(connectionString, """SELECT count(*) FROM "story_likes" WHERE "StoryId" = @targetId""", new NpgsqlParameter("targetId", storyId)));
    }

    private static async Task AssertFollowLifecycle(
        HttpClient client,
        TestUser actor,
        string creatorSlug,
        Guid creatorProfileId,
        string connectionString)
    {
        Authorize(client, actor.AccessToken);
        Assert.False(await ReadState(client, $"/api/v1/social/creators/by-slug/{creatorSlug}/follow-state"));
        Assert.Equal(0L, await RelationshipCount(connectionString, "creator_follows", "FollowerUserId", actor.UserId, "CreatorProfileId", creatorProfileId));

        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/creators/{creatorProfileId}/follow"));
        Assert.Equal(1L, await RelationshipCount(connectionString, "creator_follows", "FollowerUserId", actor.UserId, "CreatorProfileId", creatorProfileId));
        Assert.Equal(1L, await Scalar<long>(connectionString, """SELECT count(*) FROM "creator_follows" WHERE "CreatorProfileId" = @targetId""", new NpgsqlParameter("targetId", creatorProfileId)));

        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/creators/{creatorProfileId}/follow"));
        Assert.Equal(1L, await RelationshipCount(connectionString, "creator_follows", "FollowerUserId", actor.UserId, "CreatorProfileId", creatorProfileId));

        Assert.False(await Mutate(client, HttpMethod.Delete, $"/api/v1/creators/{creatorProfileId}/follow"));
        Assert.Equal(0L, await RelationshipCount(connectionString, "creator_follows", "FollowerUserId", actor.UserId, "CreatorProfileId", creatorProfileId));

        Assert.False(await Mutate(client, HttpMethod.Delete, $"/api/v1/creators/{creatorProfileId}/follow"));
        Assert.Equal(0L, await Scalar<long>(connectionString, """SELECT count(*) FROM "creator_follows" WHERE "CreatorProfileId" = @targetId""", new NpgsqlParameter("targetId", creatorProfileId)));
    }

    private static async Task AssertSelfFollow(
        HttpClient client,
        TestUser creator,
        Guid creatorProfileId,
        string connectionString)
    {
        Authorize(client, creator.AccessToken);
        var response = await client.PutAsync($"/api/v1/creators/{creatorProfileId}/follow", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(0L, await RelationshipCount(connectionString, "creator_follows", "FollowerUserId", creator.UserId, "CreatorProfileId", creatorProfileId));
    }

    private static async Task AssertModerationRetention(
        HttpClient client,
        TestUser actor,
        TestUser moderator,
        TestUser creator,
        TestStory story,
        Guid creatorProfileId,
        string connectionString)
    {
        Authorize(client, actor.AccessToken);
        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/stories/{story.StoryId}/like"));
        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/creators/{creatorProfileId}/follow"));

        Authorize(client, moderator.AccessToken);
        await Moderation(client, "hide", "STORY", story.StoryId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/stories/{creator.CreatorSlug}/{story.StorySlug}")).StatusCode);
        Assert.Equal(1L, await RelationshipCount(connectionString, "story_likes", "UserId", actor.UserId, "StoryId", story.StoryId));
        Authorize(client, actor.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/social/stories/{story.StoryId}/like-state")).StatusCode);

        Authorize(client, moderator.AccessToken);
        await Moderation(client, "restore", "STORY", story.StoryId);
        Authorize(client, actor.AccessToken);
        Assert.True(await ReadState(client, $"/api/v1/social/stories/{story.StoryId}/like-state"));

        Authorize(client, moderator.AccessToken);
        await Moderation(client, "hide", "USER", creator.UserId);
        Assert.Equal(1L, await RelationshipCount(connectionString, "creator_follows", "FollowerUserId", actor.UserId, "CreatorProfileId", creatorProfileId));
        Authorize(client, actor.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/social/creators/by-slug/{creator.CreatorSlug}/follow-state")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/stories/{creator.CreatorSlug}/{story.StorySlug}")).StatusCode);

        Authorize(client, moderator.AccessToken);
        await Moderation(client, "restore", "USER", creator.UserId);
        Authorize(client, actor.AccessToken);
        Assert.True(await ReadState(client, $"/api/v1/social/creators/by-slug/{creator.CreatorSlug}/follow-state"));
    }

    private static async Task AssertPrivacyCleanupAndDeletionOrdering(
        HttpClient client,
        string runId,
        TestUser deletingUser,
        TestUser deletingCreator,
        TestStory story,
        Guid deletingCreatorProfileId,
        string connectionString)
    {
        var preservedCreator = await CreateActivatedUser(
            client,
            runId,
            "privacy-creator",
            "Clean Proof Preserved Creator");
        var preservedUser = await CreateActivatedUser(
            client,
            runId,
            "privacy-user",
            "Clean Proof Preserved User");
        var preservedProfileId = await Scalar<Guid>(
            connectionString,
            """SELECT "id" FROM "user_profiles" WHERE "user_id" = @userId""",
            new NpgsqlParameter("userId", preservedCreator.UserId));

        Authorize(client, preservedUser.AccessToken);
        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/stories/{story.StoryId}/like"));
        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/creators/{deletingCreatorProfileId}/follow"));
        Assert.True(await Mutate(client, HttpMethod.Put, $"/api/v1/creators/{preservedProfileId}/follow"));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:NovelVerse"] = connectionString
            })
            .Build();
        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();

        await using (var scope = provider.CreateAsyncScope())
        {
            var privacy = scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>();
            Assert.IsType<SocialPrivacyService>(privacy);
            var deletingUserResult = await privacy.UnlinkUserAsync(deletingUser.UserId);
            Assert.Equal(1, deletingUserResult.StoryLikes);
            Assert.Equal(1, deletingUserResult.OutgoingFollows);
            Assert.Equal(0, deletingUserResult.IncomingFollows);
            Assert.InRange(deletingUserResult.NotificationActorsScrubbed, 0, 1);
            Assert.Equal(1, deletingUserResult.NotificationOutboxActorsScrubbed);
            Assert.Equal(
                new SocialPrivacyResult(0, 0, 0),
                await privacy.UnlinkUserAsync(deletingUser.UserId));

            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            Assert.False(await db.Notifications.AnyAsync(item =>
                item.ActorUserId == deletingUser.UserId ||
                item.RecipientUserId == deletingUser.UserId));
            Assert.False(await db.NotificationOutboxEvents.AnyAsync(item =>
                item.ActorUserId == deletingUser.UserId ||
                item.RecipientUserId == deletingUser.UserId));
            Assert.Equal(1, await db.StoryLikes.CountAsync(x =>
                x.UserId == preservedUser.UserId &&
                x.StoryId == story.StoryId));
            Assert.Equal(1, await db.CreatorFollows.CountAsync(x =>
                x.FollowerUserId == preservedUser.UserId &&
                x.CreatorProfileId == preservedProfileId));
            Assert.Equal(1, await db.CreatorFollows.CountAsync(x =>
                x.FollowerUserId == preservedUser.UserId &&
                x.CreatorProfileId == deletingCreatorProfileId));
            Assert.Equal(1, await db.Users
                .Where(x => x.Id == deletingUser.UserId)
                .ExecuteDeleteAsync());
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var result = await scope.ServiceProvider
                .GetRequiredService<ISocialPrivacyService>()
                .UnlinkUserAsync(deletingCreator.UserId);
            db.UserProfiles.Remove(await db.UserProfiles.SingleAsync(x =>
                x.Id == deletingCreatorProfileId));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            Assert.Equal(0, result.StoryLikes);
            Assert.Equal(0, result.OutgoingFollows);
            Assert.Equal(1, result.IncomingFollows);
            Assert.Equal(1, result.ReportsUnlinked);
            Assert.True(result.NotificationOutboxDeleted > 0);
            Assert.False(await db.Notifications.AnyAsync(item =>
                item.ActorUserId == deletingCreator.UserId ||
                item.RecipientUserId == deletingCreator.UserId));
            Assert.False(await db.NotificationOutboxEvents.AnyAsync(item =>
                item.ActorUserId == deletingCreator.UserId ||
                item.RecipientUserId == deletingCreator.UserId));
            Assert.Equal(1, await db.ModerationReports.CountAsync(report =>
                report.ReporterUserId == null && report.CommentEvidence != null));
            Assert.False(await db.UserProfiles.AnyAsync(x =>
                x.Id == deletingCreatorProfileId));
            Assert.Equal(1, await db.CreatorFollows.CountAsync(x =>
                x.FollowerUserId == preservedUser.UserId &&
                x.CreatorProfileId == preservedProfileId));
            Assert.Equal(
                new SocialPrivacyResult(0, 0, 0),
                await scope.ServiceProvider
                    .GetRequiredService<ISocialPrivacyService>()
                    .UnlinkUserAsync(deletingCreator.UserId));
        }

        Assert.Equal(0L, await Scalar<long>(
            connectionString,
            """
            SELECT count(*)
            FROM creator_follows follows
            LEFT JOIN users follower ON follower.id = follows."FollowerUserId"
            LEFT JOIN user_profiles profile ON profile.id = follows."CreatorProfileId"
            WHERE follower.id IS NULL OR profile.id IS NULL
            """));
        Assert.Equal(1L, await Scalar<long>(
            connectionString,
            """SELECT count(*) FROM "story_likes" WHERE "StoryId" = @storyId""",
            new NpgsqlParameter("storyId", story.StoryId)));
    }

    private static async Task<TestUser> CreateActivatedUser(
        HttpClient client,
        string runId,
        string suffix,
        string displayName)
    {
        var providerSubject = $"clean-proof-{runId}-{suffix}";
        var email = $"{providerSubject}@example.test";
        var initial = await SignIn(client, providerSubject, email, displayName);
        Authorize(client, initial.AccessToken);

        using var documents = JsonDocument.Parse(await client.GetStringAsync("/api/v1/legal-documents/current"));
        var requiredIds = documents.RootElement.EnumerateArray()
            .Where(x => x.GetProperty("isRequired").GetBoolean())
            .Select(x => x.GetProperty("id").GetGuid())
            .ToArray();
        Assert.NotEmpty(requiredIds);
        var acceptance = await client.PostAsJsonAsync("/api/v1/legal-acceptances", new
        {
            legalDocumentIds = requiredIds,
            acceptanceSource = "DEVELOPMENT"
        });
        Assert.Equal(HttpStatusCode.OK, acceptance.StatusCode);

        var creatorSlug = $"clean-{suffix}-{runId}";
        var profile = await client.PutAsJsonAsync("/api/v1/users/me/profile", new
        {
            displayName,
            creatorSlug
        });
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);

        var activated = await SignIn(client, providerSubject, email, displayName);
        return activated with { CreatorSlug = creatorSlug };
    }

    private static async Task<TestUser> SignIn(
        HttpClient client,
        string providerSubject,
        string email,
        string displayName)
    {
        client.DefaultRequestHeaders.Authorization = null;
        var response = await client.PostAsJsonAsync("/api/v1/dev/auth/social-sign-in", new
        {
            provider = "GOOGLE",
            providerSubject,
            email,
            displayName
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return new(
            json.RootElement.GetProperty("user").GetProperty("id").GetGuid(),
            json.RootElement.GetProperty("tokens").GetProperty("accessToken").GetString()!,
            providerSubject,
            email,
            displayName,
            string.Empty);
    }

    private static async Task SetModeratorRole(HttpClient client, Guid userId)
    {
        client.DefaultRequestHeaders.Authorization = null;
        var response = await client.PutAsJsonAsync($"/api/v1/dev/auth/users/{userId}/role", new { role = "MODERATOR" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<TestStory> CreatePublishedStory(HttpClient client, TestUser creator, string runId)
    {
        Authorize(client, creator.AccessToken);
        using var categories = JsonDocument.Parse(await client.GetStringAsync("/api/v1/categories"));
        var categoryId = categories.RootElement.EnumerateArray()
            .First(x => x.GetProperty("isActive").GetBoolean())
            .GetProperty("id").GetGuid();

        var createStory = await client.PostAsJsonAsync("/api/v1/creator/stories", new
        {
            title = $"Clean database social proof {runId}",
            slug = (string?)null,
            synopsis = "Clean database release proof",
            languageCode = "th",
            visibility = "PUBLIC",
            contentRating = "GENERAL",
            coverMediaAssetId = (Guid?)null,
            categoryIds = new[] { categoryId },
            tags = new[] { "clean-proof" },
            storyType = "NOVEL",
            readingMode = "VERTICAL"
        });
        Assert.Equal(HttpStatusCode.Created, createStory.StatusCode);
        using var storyJson = JsonDocument.Parse(await createStory.Content.ReadAsStringAsync());
        var storyId = storyJson.RootElement.GetProperty("id").GetGuid();
        var storySlug = storyJson.RootElement.GetProperty("slug").GetString()!;

        var createEpisode = await client.PostAsJsonAsync($"/api/v1/creator/stories/{storyId}/episodes", new
        {
            title = "Clean proof episode",
            episodeNumber = 1,
            sortOrder = 1,
            slug = (string?)null,
            synopsis = "Clean proof episode",
            visibility = "PUBLIC"
        });
        Assert.Equal(HttpStatusCode.Created, createEpisode.StatusCode);
        using var episodeJson = JsonDocument.Parse(await createEpisode.Content.ReadAsStringAsync());
        var episodeId = episodeJson.RootElement.GetProperty("id").GetGuid();
        var episodeSlug = episodeJson.RootElement.GetProperty("slug").GetString()!;

        var content = await client.PutAsJsonAsync($"/api/v1/creator/stories/{storyId}/episodes/{episodeId}/content", new
        {
            blocks = new[] { new { type = "TEXT", textContent = "Clean database proof content.", mediaAssetId = (Guid?)null } }
        });
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/creator/stories/{storyId}/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/creator/stories/{storyId}/episodes/{episodeId}/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/stories/{creator.CreatorSlug}/{storySlug}")).StatusCode);
        return new(storyId, storySlug, episodeId, episodeSlug);
    }

    private async Task AssertCommunityFoundation(
        HttpClient client,
        TestUser reader,
        TestUser creator,
        TestUser moderator,
        TestStory story,
        string connectionString)
    {
        var storyPath = $"/api/v1/stories/{Uri.EscapeDataString(creator.CreatorSlug)}/{Uri.EscapeDataString(story.StorySlug)}/comments";
        var episodePath = $"/api/v1/stories/{Uri.EscapeDataString(creator.CreatorSlug)}/{Uri.EscapeDataString(story.StorySlug)}/episodes/{Uri.EscapeDataString(story.EpisodeSlug)}/comments";
        Authorize(client, reader.AccessToken);

        async Task<(HttpStatusCode Status, JsonDocument Json)> Create(
            string path, string key, string body, bool spoiler = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(new { body, isSpoiler = spoiler })
            };
            request.Headers.Add("Idempotency-Key", key);
            var response = await client.SendAsync(request);
            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty);
            return (response.StatusCode, json);
        }

        Authorize(client, creator.AccessToken);
        using (var oversizedRequest = new HttpRequestMessage(HttpMethod.Post, storyPath)
        {
            Content = JsonContent.Create(new { body = new string('x', 17 * 1024), isSpoiler = false })
        })
        {
            oversizedRequest.Headers.Add("Idempotency-Key", "clean-community-oversized");
            using var oversized = await client.SendAsync(oversizedRequest);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
            Assert.Equal("application/problem+json", oversized.Content.Headers.ContentType?.MediaType);
        }
        Authorize(client, reader.AccessToken);

        var root = await Create(storyPath, "clean-community-story", "สวัสดี\r\n🙂", true);
        Assert.Equal(HttpStatusCode.Created, root.Status);
        Assert.Equal("สวัสดี\n🙂", root.Json.RootElement.GetProperty("body").GetString());
        var rootId = root.Json.RootElement.GetProperty("id").GetGuid();
        var rootTag = root.Json.RootElement.GetProperty("editTag").GetString()!;
        AssertOwnerProjection(root.Json.RootElement);

        var replay = await Create(storyPath, "clean-community-story", "สวัสดี\r\n🙂", true);
        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(rootId, replay.Json.RootElement.GetProperty("id").GetGuid());
        AssertOwnerProjection(replay.Json.RootElement);

        var episodeRoot = await Create(episodePath, "clean-community-episode", "Episode discussion");
        Assert.Equal(HttpStatusCode.Created, episodeRoot.Status);

        var reply = await Create($"/api/v1/comments/{rootId}/replies", "clean-community-reply", "Reply");
        Assert.Equal(HttpStatusCode.Created, reply.Status);
        var replyId = reply.Json.RootElement.GetProperty("id").GetGuid();
        AssertOwnerProjection(reply.Json.RootElement);

        client.DefaultRequestHeaders.Authorization = null;
        foreach (var path in new[]
        {
            storyPath + "?sort=OLDEST&pageSize=20",
            storyPath + "?sort=NEWEST&pageSize=20",
            episodePath,
            $"/api/v1/comments/{rootId}/replies"
        })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var anonymousPage = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            foreach (var item in anonymousPage.RootElement.GetProperty("items").EnumerateArray())
            {
                Assert.False(item.GetProperty("isOwnedByViewer").GetBoolean());
                Assert.False(item.GetProperty("canEdit").GetBoolean());
                Assert.False(item.GetProperty("canDelete").GetBoolean());
                Assert.Equal(JsonValueKind.Null, item.GetProperty("editTag").ValueKind);
            }
        }

        Authorize(client, reader.AccessToken);
        using (var ownerPage = JsonDocument.Parse(await client.GetStringAsync(storyPath)))
        {
            var ownerRoot = ownerPage.RootElement.GetProperty("items").EnumerateArray()
                .Single(item => item.GetProperty("id").GetGuid() == rootId);
            AssertOwnerProjection(ownerRoot);
        }
        using var edit = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/comments/{rootId}")
        {
            Content = JsonContent.Create(new { body = "Edited clean proof", isSpoiler = false })
        };
        edit.Headers.TryAddWithoutValidation("If-Match", rootTag);
        using var editResponse = await client.SendAsync(edit);
        Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);
        var editedTag = editResponse.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrWhiteSpace(editedTag));

        using var stale = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/comments/{rootId}")
        {
            Content = JsonContent.Create(new { body = "Stale", isSpoiler = false })
        };
        stale.Headers.TryAddWithoutValidation("If-Match", rootTag);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(stale)).StatusCode);

        Authorize(client, creator.AccessToken);
        using (var like = await client.PutAsync($"/api/v1/comments/{rootId}/like", null))
        {
            Assert.Equal(HttpStatusCode.OK, like.StatusCode);
            using var likeJson = JsonDocument.Parse(await like.Content.ReadAsStringAsync());
            Assert.Equal(1, likeJson.RootElement.GetProperty("likeCount").GetInt32());
            Assert.True(likeJson.RootElement.GetProperty("isLikedByViewer").GetBoolean());
        }
        Assert.Equal(HttpStatusCode.OK,
            (await client.PutAsync($"/api/v1/comments/{rootId}/like", null)).StatusCode);
        using var report = await client.PostAsJsonAsync($"/api/v1/comments/{rootId}/reports", new
        {
            reason = "HARASSMENT",
            comment = "Clean database Community C proof"
        });
        Assert.Equal(HttpStatusCode.Created, report.StatusCode);
        using var reportJson = JsonDocument.Parse(await report.Content.ReadAsStringAsync());
        var reportId = reportJson.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(1L, await Scalar<long>(connectionString,
            "SELECT count(*) FROM comment_report_evidence WHERE report_id = @reportId AND comment_id = @commentId",
            new NpgsqlParameter("reportId", reportId), new NpgsqlParameter("commentId", rootId)));
        Assert.Equal(1L, await Scalar<long>(connectionString,
            "SELECT count(*) FROM pg_constraint WHERE conname = 'ak_moderation_reports_id_target_type_target_id'"));
        Assert.Equal(1L, await Scalar<long>(connectionString,
            "SELECT count(*) FROM pg_constraint WHERE conname = 'FK_comment_report_evidence_moderation_reports_report_id_target~' AND contype = 'f'"));
        Assert.Equal(1L, await Scalar<long>(connectionString,
            "SELECT count(*) FROM pg_constraint WHERE conname = 'ck_comment_report_evidence_integrity_hash_length' AND contype = 'c'"));
        Assert.Equal(32, await Scalar<int>(connectionString,
            "SELECT octet_length(integrity_hash) FROM comment_report_evidence WHERE report_id = @reportId",
            new NpgsqlParameter("reportId", reportId)));

        Authorize(client, moderator.AccessToken);
        using (var hide = await client.PostAsJsonAsync("/api/v1/moderation/actions/hide", new
        {
            targetType = "COMMENT", targetId = rootId, reportId, reasonCode = "HARASSMENT",
            note = "Clean database Community C proof", operationId = Guid.NewGuid()
        }))
            Assert.Equal(HttpStatusCode.OK, hide.StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        using (var concealed = JsonDocument.Parse(await client.GetStringAsync(storyPath)))
            Assert.DoesNotContain(concealed.RootElement.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("id").GetGuid() == rootId);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/comments/{rootId}/replies")).StatusCode);
        Authorize(client, moderator.AccessToken);
        using (var restore = await client.PostAsJsonAsync("/api/v1/moderation/actions/restore", new
        {
            targetType = "COMMENT", targetId = rootId, reportId = (Guid?)null, reasonCode = "OTHER",
            note = "Clean database Community C restore", operationId = Guid.NewGuid()
        }))
            Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Authorize(client, creator.AccessToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.DeleteAsync($"/api/v1/comments/{rootId}/like")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.DeleteAsync($"/api/v1/comments/{rootId}/like")).StatusCode);

        Authorize(client, reader.AccessToken);
        using var postModerationPage = JsonDocument.Parse(await client.GetStringAsync(storyPath));
        var postModerationTag = postModerationPage.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == rootId)
            .GetProperty("editTag").GetString()!;

        var replyTag = reply.Json.RootElement.GetProperty("editTag").GetString()!;
        using var deleteReply = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/comments/{replyId}");
        deleteReply.Headers.TryAddWithoutValidation("If-Match", replyTag);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(deleteReply)).StatusCode);

        var visibleReply = await Create($"/api/v1/comments/{rootId}/replies", "clean-community-reply-2", "Visible reply");
        Assert.Equal(HttpStatusCode.Created, visibleReply.Status);
        using (var limitedRequest = new HttpRequestMessage(HttpMethod.Post, storyPath)
        {
            Content = JsonContent.Create(new { body = "must not persist", isSpoiler = false })
        })
        {
            limitedRequest.Headers.Add("Idempotency-Key", "clean-community-limited");
            using var limited = await client.SendAsync(limitedRequest);
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
            Assert.NotNull(limited.Headers.RetryAfter);
        }
        Authorize(client, creator.AccessToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PutAsync($"/api/v1/comments/{rootId}/like", null)).StatusCode);
        Authorize(client, reader.AccessToken);
        using var deleteRoot = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/comments/{rootId}");
        deleteRoot.Headers.TryAddWithoutValidation("If-Match", postModerationTag);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(deleteRoot)).StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        using var tombstones = JsonDocument.Parse(await client.GetStringAsync(storyPath));
        var tombstone = tombstones.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == rootId);
        Assert.True(tombstone.GetProperty("isTombstone").GetBoolean());
        Assert.Equal(JsonValueKind.Null, tombstone.GetProperty("body").ValueKind);
        Assert.False(tombstone.GetProperty("isOwnedByViewer").GetBoolean());
        Assert.False(tombstone.GetProperty("canEdit").GetBoolean());
        Assert.False(tombstone.GetProperty("canDelete").GetBoolean());
        Assert.Equal(JsonValueKind.Null, tombstone.GetProperty("editTag").ValueKind);
        Assert.Equal(0L, await Scalar<long>(connectionString,
            "SELECT count(*) FROM comment_likes WHERE comment_id = @commentId",
            new NpgsqlParameter("commentId", rootId)));

        Assert.Equal(18L, await Scalar<long>(connectionString,
            "SELECT count(*) FROM \"__EFMigrationsHistory\""));
        Assert.Equal(1L, await Scalar<long>(connectionString,
            "SELECT count(*) FROM community_threads WHERE story_id = @storyId",
            new NpgsqlParameter("storyId", story.StoryId)));
        output.WriteLine("Community A/C: CRUD, replay, Like/Unlike, report evidence, moderator Hide/Restore, anonymous concealment, edit conflict, delete/tombstone and schema proof passed.");

        static void AssertOwnerProjection(JsonElement comment)
        {
            Assert.True(comment.GetProperty("isOwnedByViewer").GetBoolean());
            Assert.True(comment.GetProperty("canEdit").GetBoolean());
            Assert.True(comment.GetProperty("canDelete").GetBoolean());
            Assert.Equal(JsonValueKind.String, comment.GetProperty("editTag").ValueKind);
        }
    }

    private static async Task Moderation(HttpClient client, string action, string targetType, Guid targetId)
    {
        var response = await client.PostAsJsonAsync($"/api/v1/moderation/actions/{action}", new
        {
            targetType,
            targetId,
            reportId = (Guid?)null,
            reasonCode = "OTHER",
            note = "Clean database release proof"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<bool> Mutate(HttpClient client, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("isActive").GetBoolean();
    }

    private static async Task<bool> ReadState(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("isActive").GetBoolean();
    }

    private static void Authorize(HttpClient client, string accessToken) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

    private static async Task AssertStableHealth(HttpClient client, Process api)
    {
        var deadline = DateTimeOffset.UtcNow + HealthTimeout;
        var consecutive = 0;
        while (DateTimeOffset.UtcNow < deadline && consecutive < 5)
        {
            if (api.HasExited)
                throw new InvalidOperationException($"Release API exited during readiness with code {api.ExitCode}.");
            try
            {
                using var response = await client.GetAsync("/api/v1/health");
                consecutive = response.StatusCode == HttpStatusCode.OK ? consecutive + 1 : 0;
            }
            catch (HttpRequestException)
            {
                consecutive = 0;
            }

            if (consecutive < 5)
                await Task.Delay(TimeSpan.FromMilliseconds(400));
        }
        Assert.Equal(5, consecutive);
        Assert.False(api.HasExited);
    }

    private async Task RunSmokeScript(string repositoryRoot, string smokeScript, Uri baseAddress, Process api)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh",
            WorkingDirectory = repositoryRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(smokeScript);
        startInfo.ArgumentList.Add("-ApiBaseUrl");
        startInfo.ArgumentList.Add(baseAddress.ToString().TrimEnd('/'));

        using var smoke = Process.Start(startInfo) ?? throw new InvalidOperationException("API smoke process did not start.");
        var stdout = smoke.StandardOutput.ReadToEndAsync();
        var stderr = smoke.StandardError.ReadToEndAsync();
        await smoke.WaitForExitAsync().WaitAsync(ProcessTimeout);
        var outputText = await stdout;
        var errorText = await stderr;
        output.WriteLine($"Smoke output:{Environment.NewLine}{outputText}");
        Assert.False(api.HasExited);
        Assert.True(smoke.ExitCode == 0, $"Smoke failed with exit code {smoke.ExitCode}.{Environment.NewLine}{errorText}");
        Assert.Contains("PASS", outputText, StringComparison.Ordinal);
    }

    private static async Task StopProcess(Process process)
    {
        if (process.HasExited)
            return;

        if (process.CloseMainWindow())
        {
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                return;
            }
            catch (TimeoutException)
            {
                // Fall through to the same bounded process-tree stop used by local validation.
            }
        }

        process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static int ReserveLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "NovelVerseApi.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate NovelVerseApi.slnx from the test output directory.");
    }

    private static async Task<long> EngagementRowCount(string connectionString)
    {
        const string sql = """
            SELECT
                (SELECT count(*) FROM engagement_sessions) +
                (SELECT count(*) FROM engagement_activity_facts) +
                (SELECT count(*) FROM engagement_daily_viewers) +
                (SELECT count(*) FROM story_engagement_daily) +
                (SELECT count(*) FROM episode_engagement_daily)
            """;
        return await Scalar<long>(connectionString, sql);
    }

    private static async Task<long> RelationshipCount(
        string connectionString,
        string table,
        string actorColumn,
        Guid actorId,
        string targetColumn,
        Guid targetId)
    {
        var sql = $"""SELECT count(*) FROM "{table}" WHERE "{actorColumn}" = @actorId AND "{targetColumn}" = @targetId""";
        return await Scalar<long>(
            connectionString,
            sql,
            new NpgsqlParameter("actorId", actorId),
            new NpgsqlParameter("targetId", targetId));
    }

    private static Task<bool> TableExists(string connectionString, string table) =>
        Scalar<bool>(
            connectionString,
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @table)",
            new NpgsqlParameter("table", table));

    private static Task<bool> ColumnExists(string connectionString, string table, string column) =>
        Scalar<bool>(
            connectionString,
            "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @table AND column_name = @column)",
            new NpgsqlParameter("table", table),
            new NpgsqlParameter("column", column));

    private static Task<bool> ConstraintExists(string connectionString, string table, string constraint, string type) =>
        Scalar<bool>(
            connectionString,
            "SELECT EXISTS (SELECT 1 FROM pg_constraint c JOIN pg_class t ON t.oid = c.conrelid WHERE t.relname = @table AND c.conname = @constraint AND c.contype::text = @type)",
            new NpgsqlParameter("table", table),
            new NpgsqlParameter("constraint", constraint),
            new NpgsqlParameter("type", type));

    private static Task<bool> ForeignKeyIsRestrictive(string connectionString, string table, string constraint) =>
        Scalar<bool>(
            connectionString,
            "SELECT EXISTS (SELECT 1 FROM pg_constraint c JOIN pg_class t ON t.oid = c.conrelid WHERE t.relname = @table AND c.conname = @constraint AND c.contype = 'f' AND c.confdeltype = 'r')",
            new NpgsqlParameter("table", table),
            new NpgsqlParameter("constraint", constraint));

    private static Task<bool> IndexMatches(string connectionString, string table, string index, bool unique) =>
        Scalar<bool>(
            connectionString,
            "SELECT EXISTS (SELECT 1 FROM pg_indexes WHERE schemaname = 'public' AND tablename = @table AND indexname = @index AND indexdef ILIKE @unique)",
            new NpgsqlParameter("table", table),
            new NpgsqlParameter("index", index),
            new NpgsqlParameter("unique", unique ? "% UNIQUE INDEX %" : "% INDEX %"));

    private static async Task<T> Scalar<T>(
        string connectionString,
        string sql,
        params NpgsqlParameter[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection)
        {
            CommandTimeout = 30
        };
        command.Parameters.AddRange(parameters);
        var result = await command.ExecuteScalarAsync();
        if (typeof(T) == typeof(DateTimeOffset) && result is DateTime dateTime)
            return (T)(object)new DateTimeOffset(DateTime.SpecifyKind(dateTime, DateTimeKind.Utc));
        return (T)result!;
    }

    private static async Task Execute(
        string connectionString,
        string sql,
        params NpgsqlParameter[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 };
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> QuerySingle<T>(
        string connectionString,
        string sql,
        Func<NpgsqlDataReader, T> map,
        params NpgsqlParameter[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 };
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        var result = map(reader);
        Assert.False(await reader.ReadAsync());
        return result;
    }

    private sealed record TestUser(
        Guid UserId,
        string AccessToken,
        string ProviderSubject,
        string Email,
        string DisplayName,
        string CreatorSlug);

    private sealed record TestStory(Guid StoryId, string StorySlug, Guid EpisodeId, string EpisodeSlug);
}
