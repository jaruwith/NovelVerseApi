using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Comment.DTO;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Requests;
using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using Xunit.Abstractions;

namespace NovelVerse.Api.Tests.Community;

[Trait("Category", "Performance")]
public sealed class CommunityPerformanceTests(
    PostgreSqlIdentityFixture fixture,
    ITestOutputHelper output) : IClassFixture<PostgreSqlIdentityFixture>
{
    [Fact]
    public async Task ViewerCapabilityProjectionHasBoundedIndexedSingleCommandPlan()
    {
        var factory = fixture.RequireFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var counter = scope.ServiceProvider.GetRequiredService<SqlCommandCounter>();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var now = DateTimeOffset.UtcNow.AddHours(-1);
        var creator = new User(Guid.NewGuid(), now); creator.Activate(now);
        var author = new User(Guid.NewGuid(), now); author.Activate(now);
        var creatorProfile = new UserProfile(Guid.NewGuid(), creator.Id, "Bounded creator", now);
        var creatorSlug = $"bounded-{Guid.NewGuid():N}";
        creatorProfile.UpdateCreatorProfile("Bounded creator", creatorSlug, now);
        var authorProfile = new UserProfile(Guid.NewGuid(), author.Id, "Bounded author", now);
        var story = new NovelVerse.Domain.Entities.Story(
            Guid.NewGuid(), creator.Id, "Bounded capability Story", $"bounded-{Guid.NewGuid():N}",
            null, "en", StoryVisibility.Public, ContentRating.General, null, now);
        story.Publish(now);
        var thread = CommunityThread.ForStory(Guid.NewGuid(), story.Id, now);
        db.AddRange(creator, author, creatorProfile, authorProfile, story, thread);
        await db.SaveChangesAsync();

        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO comments
                (id, thread_id, parent_comment_id, author_user_id, body, is_spoiler,
                 deletion_kind, moderation_visibility, created_at, updated_at, deleted_at, version,
                 creation_idempotency_key_hash, creation_request_hash)
                SELECT md5('bounded-capability-' || g::text)::uuid,
                       {thread.Id}, NULL, {author.Id}, 'bounded ' || g::text, FALSE,
                       'None', 'Visible', {now} + g * interval '1 microsecond',
                       {now} + g * interval '1 microsecond', NULL, 0,
                       decode(md5('bounded-key-a-' || g::text) || md5('bounded-key-b-' || g::text), 'hex'),
                       decode(md5('bounded-request-a-' || g::text) || md5('bounded-request-b-' || g::text), 'hex')
                FROM generate_series(1, 5000) AS g
                """);
            await db.Database.ExecuteSqlRawAsync("ANALYZE comments");
            var target = CommunityTargetIdentity.Story(creatorSlug, story.Slug);

            counter.Reset();
            var page = await service.ListRootsAsync(
                target, author.Id, CommentSort.Oldest, null, 20, default);
            Assert.Equal(1, counter.ReaderCommands);
            Assert.All(page.Items, comment => AssertCapabilities(comment));
            Assert.True(JsonSerializer.SerializeToUtf8Bytes(page).Length <= 256 * 1024);

            var planJson = await ExplainCaptured(
                db.Database.GetConnectionString()!,
                counter.LastReaderCommandText!,
                counter.LastReaderParameters);
            var plan = SummarizePlan(planJson);
            Assert.True(plan.UsesRootIndex, "The viewer-aware root projection did not use the cursor index.");

            var timings = await MeasureAsync(20, () => service.ListRootsAsync(
                target, author.Id, CommentSort.Oldest, null, 20, default));
            AssertReadBudget(timings, "viewer-aware bounded root");
            output.WriteLine(
                $"Viewer-aware bounded projection: 5,000 roots; p50/p95/max {timings}; " +
                $"EXPLAIN {plan.ExecutionMilliseconds:F2} ms; index {string.Join(", ", plan.IndexNames)}; " +
                $"planner-selected Comment sequential scan: {plan.HasCommentSequentialScan}.");
        }
        finally
        {
            await db.Comments.Where(comment => comment.ThreadId == thread.Id).ExecuteDeleteAsync();
            await db.CommunityThreads.Where(item => item.Id == thread.Id).ExecuteDeleteAsync();
            await db.Stories.Where(item => item.Id == story.Id).ExecuteDeleteAsync();
            await db.UserProfiles.Where(profile =>
                profile.UserId == creator.Id || profile.UserId == author.Id).ExecuteDeleteAsync();
            await db.Users.Where(user => user.Id == creator.Id || user.Id == author.Id).ExecuteDeleteAsync();
        }

        static void AssertCapabilities(CommentResponse comment)
        {
            Assert.True(comment.IsOwnedByViewer);
            Assert.True(comment.CanEdit);
            Assert.True(comment.CanDelete);
            Assert.NotNull(comment.EditTag);
        }
    }

    [Fact]
    public async Task MillionRowFixtureUsesBoundedIndexedSeeks()
    {
        var factory = fixture.RequireFactory();
        await using var seedScope = factory.Services.CreateAsyncScope();
        var db = seedScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        var now = DateTimeOffset.UtcNow.AddDays(-2);
        var creator = new User(Guid.NewGuid(), now); creator.Activate(now);
        creator.SetRole(UserRole.Moderator, now);
        var author = new User(Guid.NewGuid(), now); author.Activate(now);
        var cleanupActor = new User(Guid.NewGuid(), now); cleanupActor.Activate(now);
        var creatorProfile = new UserProfile(Guid.NewGuid(), creator.Id, "Scale Creator", now);
        var creatorSlug = $"community-scale-{Guid.NewGuid():N}";
        creatorProfile.UpdateCreatorProfile("Scale Creator", creatorSlug, now);
        var authorProfile = new UserProfile(Guid.NewGuid(), author.Id, "Scale Reader", now);
        var stories = new List<NovelVerse.Domain.Entities.Story>();
        var threads = new List<CommunityThread>();
        for (var index = 0; index < 10; index++)
        {
            var story = new NovelVerse.Domain.Entities.Story(
                Guid.NewGuid(), creator.Id, $"Scale Story {index}", $"scale-{index}-{Guid.NewGuid():N}",
                null, "en", StoryVisibility.Public, ContentRating.General, null, now);
            story.Publish(now);
            stories.Add(story);
            threads.Add(CommunityThread.ForStory(Guid.NewGuid(), story.Id, now));
        }
        db.AddRange(creator, author, cleanupActor, creatorProfile, authorProfile);
        db.AddRange(stories);
        db.AddRange(threads);
        await db.SaveChangesAsync();

        var threadIds = threads.Select(thread => thread.Id).ToArray();
        var seedTimer = Stopwatch.StartNew();
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO users (id, status, role, activated_at, created_at, updated_at)
            SELECT md5('community-actor-' || g::text)::uuid,
                   'Active', 'User', now(), now(), now()
            FROM generate_series(1, 10000) AS g;

            INSERT INTO user_profiles
                (id, user_id, display_name, created_at, updated_at,
                 moderation_visibility, moderation_version)
            SELECT md5('community-profile-' || g::text)::uuid,
                   md5('community-actor-' || g::text)::uuid,
                   'Scale actor ' || g::text, now(), now(), 'Visible', 0
            FROM generate_series(1, 10000) AS g;
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH fixture(thread_ids) AS (SELECT {threadIds}::uuid[])
            INSERT INTO comments
            (id, thread_id, parent_comment_id, author_user_id, body, is_spoiler,
             deletion_kind, moderation_visibility, created_at, updated_at, deleted_at, version,
             creation_idempotency_key_hash, creation_request_hash)
            SELECT
                md5('community-comment-' || g::text)::uuid,
                fixture.thread_ids[((g - 1) % 10) + 1],
                NULL,
                md5('community-actor-' || (((g - 1) % 10000) + 1)::text)::uuid,
                CASE WHEN g % 991 = 0 THEN NULL
                     WHEN g % 100 = 0 THEN repeat('ก', 4000)
                     ELSE 'scale comment ' || g::text END,
                CASE WHEN g % 991 = 0 THEN FALSE ELSE g % 17 = 0 END,
                CASE WHEN g % 991 = 0 THEN 'Author' ELSE 'None' END,
                CASE WHEN g % 997 = 0 THEN 'Hidden' ELSE 'Visible' END,
                {now} + g * interval '1 microsecond',
                {now} + g * interval '1 microsecond',
                CASE WHEN g % 991 = 0 THEN {now} + g * interval '1 microsecond' ELSE NULL END,
                0,
                decode(md5('community-key-a-' || g::text) || md5('community-key-b-' || g::text), 'hex'),
                decode(md5('community-request-a-' || g::text) || md5('community-request-b-' || g::text), 'hex')
            FROM generate_series(1, 1000000) AS g
            CROSS JOIN fixture
            """);

        var rootId = Guid.Parse(Md5Uuid("community-comment-1"));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO comments
            (id, thread_id, parent_comment_id, author_user_id, body, is_spoiler,
             deletion_kind, moderation_visibility, created_at, updated_at, deleted_at, version,
             creation_idempotency_key_hash, creation_request_hash)
            SELECT
                md5('community-reply-' || g::text)::uuid,
                {threads[0].Id}, {rootId},
                md5('community-actor-' || (((g - 1) % 10000) + 1)::text)::uuid,
                CASE WHEN g % 991 = 0 THEN NULL ELSE 'scale reply ' || g::text END,
                FALSE,
                CASE WHEN g % 991 = 0 THEN 'Author' ELSE 'None' END,
                CASE WHEN g % 997 = 0 THEN 'Hidden' ELSE 'Visible' END,
                {now} + (1000000 + g) * interval '1 microsecond',
                {now} + (1000000 + g) * interval '1 microsecond',
                CASE WHEN g % 991 = 0 THEN {now} + (1000000 + g) * interval '1 microsecond' ELSE NULL END,
                0,
                decode(md5('community-reply-key-a-' || g::text) || md5('community-reply-key-b-' || g::text), 'hex'),
                decode(md5('community-reply-request-a-' || g::text) || md5('community-reply-request-b-' || g::text), 'hex')
            FROM generate_series(1, 5000) AS g
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO comment_likes (id, user_id, comment_id, created_at)
            SELECT md5('community-like-' || g::text)::uuid,
                   CASE WHEN (g - 1) % 10 = 0 THEN {cleanupActor.Id}
                        ELSE md5('community-actor-' || ((g % 10000) + 1)::text)::uuid END,
                   md5('community-comment-' || g::text)::uuid,
                   {now} + g * interval '1 microsecond'
            FROM generate_series(1, 1000000) AS g;
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE stories SET status = 'Archived', updated_at = now()
            WHERE id = {stories[8].Id};
            UPDATE stories SET moderation_visibility = 'Hidden', updated_at = now()
            WHERE id = {stories[9].Id};
            """);
        await db.Database.ExecuteSqlRawAsync("ANALYZE comments; ANALYZE comment_likes");
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(30));
        seedTimer.Stop();

        Assert.Equal(1_005_000, await db.Comments.CountAsync());
        Assert.Equal(100_000, await db.Comments.CountAsync(comment =>
            comment.ThreadId == threads[0].Id && comment.ParentCommentId == null));
        Assert.Equal(5_000, await db.Comments.CountAsync(comment => comment.ParentCommentId == rootId));
        Assert.Equal(10_003, await db.Users.CountAsync());
        Assert.Equal(1_000_000, await db.CommentLikes.CountAsync());

        var target = CommunityTargetIdentity.Story(creatorSlug, stories[0].Slug);
        var persistence = seedScope.ServiceProvider.GetRequiredService<ICommunityPersistence>();
        var service = seedScope.ServiceProvider.GetRequiredService<ICommentService>();
        for (var warmup = 0; warmup < 5; warmup++)
            _ = await service.ListRootsAsync(target, null, CommentSort.Oldest, null, 50, default);

        var coldTimer = Stopwatch.StartNew();
        var coldPage = await service.ListRootsAsync(target, null, CommentSort.Oldest, null, 50, default);
        coldTimer.Stop();
        Assert.All(coldPage.Items, item => Assert.Equal(1, item.LikeCount));

        var timings = new List<double>();
        byte[] response = [];
        for (var iteration = 0; iteration < 40; iteration++)
        {
            var timer = Stopwatch.StartNew();
            var page = await service.ListRootsAsync(target, null, CommentSort.Oldest, null, 50, default);
            timer.Stop();
            timings.Add(timer.Elapsed.TotalMilliseconds);
            response = JsonSerializer.SerializeToUtf8Bytes(page);
        }
        timings.Sort();
        var p95 = timings[(int)Math.Ceiling(timings.Count * 0.95) - 1];
        output.WriteLine($"Warm root read p50={timings[timings.Count / 2]:F2} ms p95={p95:F2} ms max={timings[^1]:F2} ms.");
        Assert.True(response.Length <= 256 * 1024, $"Response was {response.Length} bytes.");

        var persistenceTimings = new List<double>();
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var timer = Stopwatch.StartNew();
            _ = await persistence.ListRootsAsync(target, null, CommentSort.Oldest, null, 51, default);
            timer.Stop();
            persistenceTimings.Add(timer.Elapsed.TotalMilliseconds);
        }
        persistenceTimings.Sort();
        var persistenceP95 = persistenceTimings[(int)Math.Ceiling(persistenceTimings.Count * 0.95) - 1];
        output.WriteLine($"Persistence-only warm root p95={persistenceP95:F2} ms.");
        var counter = seedScope.ServiceProvider.GetRequiredService<SqlCommandCounter>();
        var executedPlan = await ExplainCaptured(
            db.Database.GetConnectionString()!,
            counter.LastReaderCommandText!,
            counter.LastReaderParameters);
        var executedSummary = SummarizePlan(executedPlan);
        output.WriteLine($"Full projection indexes: {string.Join(", ", executedSummary.IndexNames)}.");
        output.WriteLine($"Full projection slow nodes: {string.Join(" | ", executedSummary.SlowNodes)}.");
        Assert.True(executedSummary.UsesRootIndex, "The full root projection did not use the root cursor index.");
        Assert.False(executedSummary.HasCommentSequentialScan, "The full root projection scanned Comments sequentially.");
        output.WriteLine($"Full projection EXPLAIN: execution={executedSummary.ExecutionMilliseconds:F2} ms; root index used; no Comment sequential scan.");

        var lateG = 900_001;
        var middleG = 500_001;
        var firstRead = await MeasureAsync(20, () => persistence.ListRootsAsync(
            target, null, CommentSort.Oldest, null, 51, default));
        var middleRead = await MeasureAsync(20, () => persistence.ListRootsAsync(
            target, null, CommentSort.Oldest,
            new CommentCursorPosition(now.AddTicks(middleG * 10L), Guid.Parse(Md5Uuid($"community-comment-{middleG}"))),
            51, default));
        var lateRead = await MeasureAsync(20, () => persistence.ListRootsAsync(
            target, null, CommentSort.Oldest,
            new CommentCursorPosition(now.AddTicks(lateG * 10L), Guid.Parse(Md5Uuid($"community-comment-{lateG}"))),
            51, default));
        var newestRead = await MeasureAsync(20, () => persistence.ListRootsAsync(
            target, null, CommentSort.Newest, null, 51, default));
        var replyRead = await MeasureAsync(20, () => persistence.ListRepliesAsync(
            rootId, null, null, 51, default));
        var lateRows = await persistence.ListRootsAsync(
            target, null, CommentSort.Oldest,
            new CommentCursorPosition(now.AddTicks(lateG * 10L), Guid.Parse(Md5Uuid($"community-comment-{lateG}"))),
            51, default);
        Assert.Equal(51, lateRows.Items.Count);
        var replies = await persistence.ListRepliesAsync(rootId, null, null, 51, default);
        Assert.Equal(51, replies.Items.Count);

        var explain = await Explain(
            db.Database.GetConnectionString()!, threads[0].Id,
            now.AddTicks(lateG * 10L), Guid.Parse(Md5Uuid($"community-comment-{lateG}")));
        Assert.DoesNotContain("Seq Scan", explain, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ix_comments_visible_roots_thread_created_id", explain, StringComparison.OrdinalIgnoreCase);
        var rootIndexBytes = await RelationBytes(
            db.Database.GetConnectionString()!, "ix_comments_visible_roots_thread_created_id");
        var replyIndexBytes = await RelationBytes(
            db.Database.GetConnectionString()!, "ix_comments_parent_thread_created_id");

        _ = await service.CreateRootAsync(author.Id, target,
            new CreateCommentRequest("unmeasured write warm-up"),
            $"scale-write-warmup-{Guid.NewGuid():N}", default);
        var writeTimings = new List<double>();
        counter.Reset();
        for (var iteration = 0; iteration < 10; iteration++)
        {
            var timer = Stopwatch.StartNew();
            await service.CreateRootAsync(author.Id, target,
                new CreateCommentRequest($"measured write {iteration}"), $"scale-write-{iteration}", default);
            timer.Stop();
            writeTimings.Add(timer.Elapsed.TotalMilliseconds);
        }
        writeTimings.Sort();
        var writeP95 = writeTimings[(int)Math.Ceiling(writeTimings.Count * 0.95) - 1];
        output.WriteLine($"Warm write samples: {string.Join(", ", writeTimings.Select(value => value.ToString("F2")))} ms.");
        Assert.True(writeP95 <= 150, $"Warm write p95 was {writeP95:F2} ms.");

        var replyWrite = await MeasureAsync(10, async () => await service.CreateReplyAsync(
            author.Id, rootId,
            new CreateCommentRequest($"measured reply {Guid.NewGuid():N}"),
            $"scale-reply-write-{Guid.NewGuid():N}", default));

        var mutationRoots = new List<CreateCommentResult>();
        for (var iteration = 0; iteration < 10; iteration++)
            mutationRoots.Add(await service.CreateRootAsync(author.Id, target,
                new CreateCommentRequest($"mutation root {iteration}"),
                $"scale-mutation-root-{iteration}", default));
        var editIndex = 0;
        var editWrite = await MeasureAsync(10, async () =>
        {
            var current = mutationRoots[editIndex];
            var edited = await service.EditAsync(author.Id, current.Comment.Id,
                new EditCommentRequest($"edited mutation root {editIndex}"),
                current.Comment.EditTag!, default);
            mutationRoots[editIndex] = new CreateCommentResult(edited, false);
            editIndex++;
            return edited;
        });
        var deleteIndex = 0;
        var deleteWrite = await MeasureAsync(10, async () =>
        {
            var current = mutationRoots[deleteIndex++].Comment;
            await service.DeleteAsync(author.Id, current.Id, current.EditTag!, default);
            return current.Id;
        });

        var tombstoneRoot = await service.CreateRootAsync(author.Id, target,
            new CreateCommentRequest("measured tombstone root"), "scale-tombstone-root", default);
        _ = await service.CreateReplyAsync(author.Id, tombstoneRoot.Comment.Id,
            new CreateCommentRequest("measured tombstone reply"), "scale-tombstone-reply", default);
        await service.DeleteAsync(author.Id, tombstoneRoot.Comment.Id,
            tombstoneRoot.Comment.EditTag!, default);
        var tombstoneProjection = await MeasureAsync(20, () => service.ListRootsAsync(
            target, null, CommentSort.Newest, null, 50, default));
        var tombstonePage = await service.ListRootsAsync(
            target, null, CommentSort.Newest, null, 50, default);
        Assert.Contains(tombstonePage.Items,
            item => item.Id == tombstoneRoot.Comment.Id && item.IsTombstone && item.Body is null);

        var interactions = seedScope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
        var scaleLiker = Guid.Parse(Md5Uuid("community-actor-2"));
        var unlikeTiming = await MeasureAsync(20, () => interactions.UnlikeAsync(scaleLiker, rootId, default));
        var likeTiming = await MeasureAsync(20, () => interactions.LikeAsync(scaleLiker, rootId, default));
        AssertWriteBudget(unlikeTiming, "Comment Unlike at scale");
        AssertWriteBudget(likeTiming, "Comment Like at scale");

        var moderationReports = seedScope.ServiceProvider.GetRequiredService<IModerationReportService>();
        var moderationActions = seedScope.ServiceProvider.GetRequiredService<IModerationActionService>();
        var reportTimings = new List<double>();
        var scaleReports = new List<(Guid ReportId, Guid CommentId)>();
        for (var index = 0; index < 20; index++)
        {
            var commentId = Guid.Parse(Md5Uuid($"community-comment-{(index + 1) * 10 + 1}"));
            var timer = Stopwatch.StartNew();
            var report = await moderationReports.SubmitCommentAsync(author.Id, commentId,
                new(ModerationReason.Spam, "scale evidence"), default);
            timer.Stop();
            reportTimings.Add(timer.Elapsed.TotalMilliseconds);
            scaleReports.Add((report.Id, commentId));
        }
        reportTimings.Sort();
        var reportP95 = reportTimings[(int)Math.Ceiling(reportTimings.Count * 0.95) - 1];
        Assert.True(reportP95 <= 150, $"Comment report p95 was {reportP95:F2} ms.");
        var queueTiming = await MeasureAsync(20, () => moderationReports.ListAsync(
            new(null, ModerationTargetType.Comment, null, null, "NEWEST", 1, 20), default));
        AssertReadBudget(queueTiming, "Comment moderation queue");
        var moderationIndex = 0;
        var moderationTiming = await MeasureAsync(10, async () =>
        {
            var targetReport = scaleReports[moderationIndex++];
            var hidden = await moderationActions.HideAsync(creator.Id,
                new(ModerationTargetType.Comment, targetReport.CommentId, targetReport.ReportId,
                    ModerationReason.Spam, "scale hide", Guid.NewGuid()), default);
            return await moderationActions.RestoreAsync(creator.Id,
                new(ModerationTargetType.Comment, targetReport.CommentId, null,
                    ModerationReason.Spam, "scale restore", Guid.NewGuid()), default);
        });
        AssertWriteBudget(moderationTiming, "Comment Hide/Restore pair");

        var privacy = seedScope.ServiceProvider.GetRequiredService<ISocialPrivacyService>();
        var cleanupTimer = Stopwatch.StartNew();
        var cleanupResult = await privacy.UnlinkUserAsync(cleanupActor.Id);
        cleanupTimer.Stop();
        Assert.Equal(100_000, cleanupResult.OutgoingCommentLikes);
        Assert.False(await db.CommentLikes.AnyAsync(item => item.UserId == cleanupActor.Id));

        AssertReadBudget(firstRead, "first");
        AssertReadBudget(middleRead, "middle");
        AssertReadBudget(lateRead, "late");
        AssertReadBudget(newestRead, "newest");
        AssertReadBudget(replyRead, "Replies");
        AssertWriteBudget(replyWrite, "Reply create");
        AssertWriteBudget(editWrite, "edit");
        AssertWriteBudget(deleteWrite, "delete");
        AssertReadBudget(tombstoneProjection, "tombstone projection");

        output.WriteLine($"Dataset: 1,005,000 Comments; 1,000,000 Comment Likes; target roots: 100,000; heavy-root Replies: 5,000; actors: 10,003.");
        output.WriteLine($"Seed: {seedTimer.Elapsed}; cold root: {coldTimer.Elapsed.TotalMilliseconds:F2} ms; warm read p95: {p95:F2} ms; root-create p50/p95/max: {writeTimings[writeTimings.Count / 2]:F2}/{writeP95:F2}/{writeTimings[^1]:F2} ms; response: {response.Length} bytes.");
        output.WriteLine($"Read shapes (p50/p95/max ms): first {firstRead}; middle {middleRead}; late {lateRead}; newest {newestRead}; Replies {replyRead}.");
        output.WriteLine($"Additional shapes (p50/p95/max ms): Reply create {replyWrite}; edit {editWrite}; delete {deleteWrite}; tombstone projection {tombstoneProjection}.");
        output.WriteLine($"Community C shapes (p50/p95/max ms): Like {likeTiming}; Unlike {unlikeTiming}; privacy cleanup of 100,000 outgoing Likes {cleanupTimer.Elapsed.TotalMilliseconds:F2} ms.");
        output.WriteLine($"Moderation shapes: report p50/p95/max {reportTimings[reportTimings.Count / 2]:F2}/{reportP95:F2}/{reportTimings[^1]:F2} ms; queue {queueTiming}; Hide/Restore pair {moderationTiming}.");
        output.WriteLine($"Index storage: visible-root seek {rootIndexBytes:N0} bytes; Reply/composite-FK seek {replyIndexBytes:N0} bytes.");
        output.WriteLine("Representative late-page EXPLAIN used ix_comments_visible_roots_thread_created_id and no sequential scan.");
        Assert.True(p95 <= 100, $"Warm root read p95 was {p95:F2} ms (persistence {persistenceP95:F2} ms)." );
    }

    private static async Task<Measurements> MeasureAsync<T>(int iterations, Func<Task<T>> operation)
    {
        var values = new List<double>(iterations);
        for (var index = 0; index < iterations; index++)
        {
            var timer = Stopwatch.StartNew();
            _ = await operation();
            timer.Stop();
            values.Add(timer.Elapsed.TotalMilliseconds);
        }

        values.Sort();
        return new Measurements(
            values[values.Count / 2],
            values[(int)Math.Ceiling(values.Count * 0.95) - 1],
            values[^1]);
    }

    private static void AssertReadBudget(Measurements measurements, string shape) =>
        Assert.True(measurements.P95 <= 100, $"Warm {shape} read p95 was {measurements.P95:F2} ms.");

    private static void AssertWriteBudget(Measurements measurements, string shape) =>
        Assert.True(measurements.P95 <= 150, $"Warm {shape} p95 was {measurements.P95:F2} ms.");

    private static string Md5Uuid(string value)
    {
        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(value));
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    private static async Task<string> Explain(
        string connectionString, Guid threadId, DateTimeOffset createdAt, Guid id)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
            SELECT id
            FROM comments
            WHERE thread_id = @threadId
              AND parent_comment_id IS NULL
              AND moderation_visibility = 'Visible'
              AND deletion_kind = 'None'
              AND (created_at, id) > (@createdAt, @id)
            ORDER BY created_at, id
            LIMIT 51
            """, connection);
        command.Parameters.AddWithValue("threadId", threadId);
        command.Parameters.AddWithValue("createdAt", createdAt);
        command.Parameters.AddWithValue("id", id);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<long> RelationBytes(string connectionString, string relation)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT pg_relation_size(@relation)", connection);
        command.Parameters.AddWithValue("relation", relation);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<string> ExplainCaptured(
        string connectionString,
        string sql,
        IReadOnlyList<(string Name, object? Value)> parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + sql, connection)
        {
            CommandTimeout = 30
        };
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(
                parameter.Name.TrimStart('@'), parameter.Value ?? DBNull.Value);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static PlanSummary SummarizePlan(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement[0];
        var usesRootIndex = false;
        var hasCommentSequentialScan = false;
        var indexNames = new HashSet<string>(StringComparer.Ordinal);
        var slowNodes = new List<(string Text, double TotalMilliseconds)>();
        Visit(root.GetProperty("Plan"));
        return new PlanSummary(
            root.GetProperty("Execution Time").GetDouble(),
            usesRootIndex,
            hasCommentSequentialScan,
            indexNames.Order(StringComparer.Ordinal).ToArray(),
            slowNodes.OrderByDescending(node => node.TotalMilliseconds).Take(12).Select(node => node.Text).ToArray());

        void Visit(JsonElement node)
        {
            if (node.TryGetProperty("Index Name", out var indexName))
            {
                var name = indexName.GetString();
                if (name is not null) indexNames.Add(name);
                if (string.Equals(name, "ix_comments_visible_roots_thread_created_id", StringComparison.Ordinal))
                    usesRootIndex = true;
            }
            if (node.TryGetProperty("Node Type", out var nodeType) &&
                string.Equals(nodeType.GetString(), "Seq Scan", StringComparison.Ordinal) &&
                node.TryGetProperty("Relation Name", out var relation) &&
                string.Equals(relation.GetString(), "comments", StringComparison.Ordinal))
                hasCommentSequentialScan = true;
            if (node.TryGetProperty("Actual Total Time", out var totalTime) && totalTime.GetDouble() >= 1)
            {
                var type = node.GetProperty("Node Type").GetString();
                var relationName = node.TryGetProperty("Relation Name", out var relationNameValue)
                    ? relationNameValue.GetString()
                    : null;
                var selectedIndex = node.TryGetProperty("Index Name", out var selectedIndexValue)
                    ? selectedIndexValue.GetString()
                    : null;
                var rows = node.TryGetProperty("Actual Rows", out var actualRows) ? actualRows.GetInt64() : 0;
                var loops = node.TryGetProperty("Actual Loops", out var actualLoops) ? actualLoops.GetInt64() : 0;
                slowNodes.Add(($"{type} {relationName ?? selectedIndex ?? ""} {totalTime.GetDouble():F2}ms rows={rows} loops={loops}", totalTime.GetDouble()));
            }
            if (node.TryGetProperty("Plans", out var plans))
                foreach (var child in plans.EnumerateArray()) Visit(child);
        }
    }

    private sealed record PlanSummary(
        double ExecutionMilliseconds,
        bool UsesRootIndex,
        bool HasCommentSequentialScan,
        IReadOnlyList<string> IndexNames,
        IReadOnlyList<string> SlowNodes);

    private sealed record Measurements(double P50, double P95, double Max)
    {
        public override string ToString() => $"{P50:F2}/{P95:F2}/{Max:F2}";
    }
}
