using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Comment.DTO;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Requests;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using NovelVerse.Application.Common.Exceptions;
using System.Security.Cryptography;
using System.Diagnostics;
using Xunit.Abstractions;
using DomainEpisode = NovelVerse.Domain.Entities.Episode;
using DomainStory = NovelVerse.Domain.Entities.Story;

namespace NovelVerse.Api.Tests.Notifications;

public sealed class NotificationsA2ProducerIntegrationTests(
    PostgreSqlIdentityFixture fixture,
    ITestOutputHelper output)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan[] RetrySchedule =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(1),
        TimeSpan.FromHours(1)
    ];

    [Fact]
    public async Task CommunityProducersAreAtomicReplaySafeBodyFreeAndMaterializable()
    {
        var data = await SeedCommunityAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var interactions = scope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();

        var storyRoot = await comments.CreateRootAsync(
            data.Actor.Id,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.Story.Slug),
            new CreateCommentRequest("private story body ไทย🙂"),
            $"a2-story-{Guid.NewGuid():N}",
            default);
        var replyKey = $"a2-reply-{Guid.NewGuid():N}";
        var reply = await comments.CreateReplyAsync(
            data.Other.Id,
            storyRoot.Comment.Id,
            new CreateCommentRequest("private reply body e\u0301"),
            replyKey,
            default);
        var replay = await comments.CreateReplyAsync(
            data.Other.Id,
            storyRoot.Comment.Id,
            new CreateCommentRequest("private reply body e\u0301"),
            replyKey,
            default);
        Assert.True(replay.IsReplay);
        Assert.Equal(reply.Comment.Id, replay.Comment.Id);

        var episodeRoot = await comments.CreateRootAsync(
            data.Actor.Id,
            CommunityTargetIdentity.Episode(
                data.CreatorSlug, data.Story.Slug, data.Episode.Slug),
            new CreateCommentRequest("private episode body"),
            $"a2-episode-{Guid.NewGuid():N}",
            default);

        await interactions.LikeAsync(data.Other.Id, storyRoot.Comment.Id, default);
        await interactions.LikeAsync(data.Other.Id, storyRoot.Comment.Id, default);
        await interactions.UnlikeAsync(data.Other.Id, storyRoot.Comment.Id, default);
        await interactions.LikeAsync(data.Other.Id, storyRoot.Comment.Id, default);

        _ = await comments.CreateRootAsync(
            data.Creator.Id,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.Story.Slug),
            new CreateCommentRequest("creator self comment"),
            $"a2-self-{Guid.NewGuid():N}",
            default);

        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var events = await db.NotificationOutboxEvents.AsNoTracking()
            .Where(item =>
                item.SourceAggregateId == storyRoot.Comment.Id ||
                item.SourceAggregateId == reply.Comment.Id ||
                item.SourceAggregateId == episodeRoot.Comment.Id ||
                item.TargetId == storyRoot.Comment.Id)
            .OrderBy(item => item.OccurredAt)
            .ToArrayAsync();

        Assert.Single(events, item => item.EventType == NotificationEventType.CommentReplyCreated);
        Assert.Single(events, item => item.EventType == NotificationEventType.CommentLikeCreated);
        Assert.Equal(2, events.Count(item => item.EventType == NotificationEventType.CreatorContentCommentCreated));
        Assert.DoesNotContain(events, item => item.RecipientUserId == data.Creator.Id &&
                                               item.ActorUserId == data.Creator.Id);
        Assert.All(events, item =>
        {
            Assert.DoesNotContain("private", item.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("body", item.Payload, StringComparison.OrdinalIgnoreCase);
        });

        var sourceEventIds = events.Select(source => source.Id).ToArray();
        await ProcessAvailableAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(events.Length, await db.Notifications.CountAsync(item =>
            sourceEventIds.Contains(item.SourceEventId)));
    }

    [Fact]
    public async Task FollowProducerUsesLifetimeDedupeAndNoProfileRoute()
    {
        var data = await SeedCommunityAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var social = scope.ServiceProvider.GetRequiredService<ISocialEngagementService>();

        await social.FollowAsync(data.Actor.Id, data.CreatorProfile.Id, default);
        await social.FollowAsync(data.Actor.Id, data.CreatorProfile.Id, default);
        await social.UnfollowAsync(data.Actor.Id, data.CreatorProfile.Id, default);
        await social.FollowAsync(data.Actor.Id, data.CreatorProfile.Id, default);

        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var source = await db.NotificationOutboxEvents.AsNoTracking().SingleAsync(item =>
            item.EventType == NotificationEventType.CreatorFollowCreated &&
            item.ActorUserId == data.Actor.Id &&
            item.TargetId == data.CreatorProfile.Id);
        Assert.Equal(data.Creator.Id, source.RecipientUserId);
        Assert.Equal("{}", source.Payload);

        await ProcessAvailableAsync();
        db.ChangeTracker.Clear();
        var inbox = await db.Notifications.AsNoTracking()
            .SingleAsync(item => item.SourceEventId == source.Id);
        Assert.Null(inbox.TargetRouteSnapshot);
    }

    [Fact]
    public async Task ModerationTerminalAndVisibilityProducersAreSystemSafeAndReplaySafe()
    {
        var data = await SeedCommunityAsync();
        var reportId = Guid.NewGuid();
        var actionReportId = Guid.NewGuid();
        await using (var seed = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var seedDb = seed.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var now = DateTimeOffset.UtcNow;
            seedDb.ModerationReports.AddRange(
                new ModerationReport(reportId, data.Actor.Id, ModerationTargetType.Story,
                    data.Story.Id, ModerationReason.Spam, "restricted report detail", now),
                new ModerationReport(actionReportId, data.Other.Id, ModerationTargetType.Story,
                    data.Story.Id, ModerationReason.Other, "restricted evidence", now));
            await seedDb.SaveChangesAsync();
        }

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var reports = scope.ServiceProvider.GetRequiredService<IModerationReportService>();
        var actions = scope.ServiceProvider.GetRequiredService<IModerationActionService>();
        _ = await reports.WorkflowAsync(data.Moderator.Id, reportId,
            new ModerationWorkflowRequest(ModerationReportStatus.Dismissed, "private note"), default);

        var hideOperationId = Guid.NewGuid();
        var hide = new ModerationActionRequest(
            ModerationTargetType.Story,
            data.Story.Id,
            actionReportId,
            ModerationReason.Other,
            "moderator-only reason",
            hideOperationId);
        _ = await actions.HideAsync(data.Moderator.Id, hide, default);
        _ = await actions.HideAsync(data.Moderator.Id, hide, default);

        var restoreOperationId = Guid.NewGuid();
        _ = await actions.RestoreAsync(data.Moderator.Id,
            new ModerationActionRequest(
                ModerationTargetType.Story,
                data.Story.Id,
                null,
                ModerationReason.Other,
                "not public",
                restoreOperationId),
            default);

        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var produced = await db.NotificationOutboxEvents.AsNoTracking()
            .Where(item => item.SourceAggregateId == reportId ||
                           item.SourceAggregateId == actionReportId ||
                           item.SourceAggregateId == hideOperationId ||
                           item.SourceAggregateId == restoreOperationId)
            .ToArrayAsync();
        Assert.Equal(2, produced.Count(item => item.EventType == NotificationEventType.ModerationReportResolved));
        Assert.Equal(2, produced.Count(item => item.EventType == NotificationEventType.ModerationVisibilityChanged));
        Assert.All(produced, item =>
        {
            Assert.Null(item.ActorUserId);
            Assert.Null(item.ActorDisplaySnapshot);
            Assert.DoesNotContain("reason", item.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("note", item.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("evidence", item.Payload, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task IneligibleRecipientsAndSelfEventsCreateNoProducerIntent()
    {
        var data = await SeedCommunityAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var self = await comments.CreateRootAsync(
            data.Creator.Id,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.Story.Slug),
            new CreateCommentRequest("self remains suppressed"),
            $"a2-self-ineligible-{Guid.NewGuid():N}",
            default);
        await db.Users.Where(user => user.Id == data.Creator.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.Status, UserStatus.Suspended));

        var source = await comments.CreateRootAsync(
            data.Actor.Id,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.Story.Slug),
            new CreateCommentRequest("source still commits"),
            $"a2-ineligible-{Guid.NewGuid():N}",
            default);

        Assert.True(await db.Comments.AnyAsync(item => item.Id == source.Comment.Id));
        Assert.False(await db.NotificationOutboxEvents.AnyAsync(item =>
            item.SourceAggregateId == source.Comment.Id || item.SourceAggregateId == self.Comment.Id));
    }

    [Fact]
    public async Task ProducerIntentConflictRollsBackTheRawSqlSourceMutation()
    {
        var data = await SeedCommunityAsync();
        var commentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var route = new NotificationRouteDescriptor(
            NotificationRouteFamily.Story,
            data.CreatorSlug,
            data.Story.Slug,
            CommentId: commentId);

        await using (var seed = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var writer = seed.ServiceProvider.GetRequiredService<INotificationOutboxWriter>();
            var db = seed.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            _ = await writer.AddAsync(new CreatorContentCommentNotificationEvent(
                now,
                data.Actor.Id,
                "Actor",
                data.Creator.Id,
                commentId,
                new CommentNotificationPayload(data.Story.Title, route)).ToIntent());
            await db.SaveChangesAsync();
            await db.NotificationOutboxEvents
                .Where(item => item.SourceAggregateId == commentId)
                .ExecuteUpdateAsync(update => update.SetProperty(
                    item => item.Payload,
                    "{\"targetTitle\":\"mismatched\",\"route\":null}"));
        }

        await using (var source = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var persistence = source.ServiceProvider.GetRequiredService<ICommunityPersistence>();
            await Assert.ThrowsAsync<ConflictException>(() => persistence.CreateRootAsync(
                new CommunityCreateCommand(
                    commentId,
                    data.Actor.Id,
                    CommunityTargetIdentity.Story(data.CreatorSlug, data.Story.Slug),
                    null,
                    "source must roll back",
                    false,
                    SHA256.HashData("a2-atomic-key"u8),
                    SHA256.HashData("a2-atomic-request"u8),
                    now),
                default));
        }

        await using var verify = fixture.RequireFactory().Services.CreateAsyncScope();
        Assert.False(await verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .Comments.AnyAsync(comment => comment.Id == commentId));
    }

    [Fact]
    public async Task ProducerSourceOverheadIsMeasuredAcrossAllApprovedEventFamilies()
    {
        const int samples = 30;
        var data = await SeedCommunityAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var interactions = scope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
        var social = scope.ServiceProvider.GetRequiredService<ISocialEngagementService>();
        var reports = scope.ServiceProvider.GetRequiredService<IModerationReportService>();
        var actions = scope.ServiceProvider.GetRequiredService<IModerationActionService>();
        var counter = scope.ServiceProvider.GetRequiredService<SqlCommandCounter>();

        var replyRoots = new List<Guid>(samples);
        for (var index = 0; index < samples; index++)
        {
            var root = await comments.CreateRootAsync(
                data.Actor.Id,
                CommunityTargetIdentity.Story(data.CreatorSlug, data.Story.Slug),
                new CreateCommentRequest($"reply target {index}"),
                $"a2-perf-root-{Guid.NewGuid():N}",
                default);
            replyRoots.Add(root.Comment.Id);
        }

        await MeasureAsync("reply", samples, counter, index => comments.CreateReplyAsync(
            data.Other.Id,
            replyRoots[index],
            new CreateCommentRequest($"reply {index}"),
            $"a2-perf-reply-{Guid.NewGuid():N}",
            default));
        await MeasureAsync("comment_like", samples, counter, index =>
            interactions.LikeAsync(data.Other.Id, replyRoots[index], default));
        await MeasureAsync("story_comment", samples, counter, index => comments.CreateRootAsync(
            data.Actor.Id,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.Story.Slug),
            new CreateCommentRequest($"story comment {index}"),
            $"a2-perf-story-{Guid.NewGuid():N}",
            default));
        await MeasureAsync("episode_comment", samples, counter, index => comments.CreateRootAsync(
            data.Actor.Id,
            CommunityTargetIdentity.Episode(data.CreatorSlug, data.Story.Slug, data.Episode.Slug),
            new CreateCommentRequest($"episode comment {index}"),
            $"a2-perf-episode-{Guid.NewGuid():N}",
            default));

        var followers = new List<User>(samples);
        for (var index = 0; index < samples; index++)
        {
            var follower = ActiveUser(DateTimeOffset.UtcNow);
            followers.Add(follower);
            db.Users.Add(follower);
            db.UserProfiles.Add(Profile(follower, $"Follower {index}", null, DateTimeOffset.UtcNow));
        }
        await db.SaveChangesAsync();
        await MeasureAsync("follow", samples, counter, index =>
            social.FollowAsync(followers[index].Id, data.CreatorProfile.Id, default));

        var reportIds = new List<Guid>(samples);
        for (var index = 0; index < samples; index++)
        {
            var reportId = Guid.NewGuid();
            reportIds.Add(reportId);
            db.ModerationReports.Add(new ModerationReport(
                reportId,
                data.Actor.Id,
                ModerationTargetType.Story,
                Guid.NewGuid(),
                ModerationReason.Other,
                null,
                DateTimeOffset.UtcNow));
        }

        var moderatedStories = new List<DomainStory>(samples);
        for (var index = 0; index < samples; index++)
        {
            var story = new DomainStory(
                Guid.NewGuid(),
                data.Creator.Id,
                $"Moderated {index}",
                $"a2-moderated-{Guid.NewGuid():N}",
                null,
                "th",
                StoryVisibility.Public,
                ContentRating.General,
                null,
                DateTimeOffset.UtcNow);
            story.Publish(DateTimeOffset.UtcNow);
            moderatedStories.Add(story);
            db.Stories.Add(story);
        }
        await db.SaveChangesAsync();

        await MeasureAsync("report_terminal", samples, counter, index => reports.WorkflowAsync(
            data.Moderator.Id,
            reportIds[index],
            new ModerationWorkflowRequest(ModerationReportStatus.Dismissed, null),
            default));
        await MeasureAsync("visibility_hide", samples, counter, index => actions.HideAsync(
            data.Moderator.Id,
            new ModerationActionRequest(
                ModerationTargetType.Story,
                moderatedStories[index].Id,
                null,
                ModerationReason.Other,
                null,
                Guid.NewGuid()),
            default));
    }

    private async Task MeasureAsync<T>(
        string name,
        int samples,
        SqlCommandCounter counter,
        Func<int, Task<T>> operation)
    {
        var durations = new double[samples];
        var commands = new int[samples];
        for (var index = 0; index < samples; index++)
        {
            counter.Reset();
            var timer = Stopwatch.StartNew();
            _ = await operation(index);
            timer.Stop();
            durations[index] = timer.Elapsed.TotalMilliseconds;
            commands[index] = counter.TotalCommands;
        }

        Array.Sort(durations);
        Array.Sort(commands);
        var p50 = durations[(int)Math.Ceiling(samples * 0.50) - 1];
        var p95 = durations[(int)Math.Ceiling(samples * 0.95) - 1];
        var commandP50 = commands[(int)Math.Ceiling(samples * 0.50) - 1];
        var commandMax = commands[^1];
        output.WriteLine(
            $"A2_SOURCE_PERF type={name} samples={samples} p50_ms={p50:F3} p95_ms={p95:F3} command_p50={commandP50} command_max={commandMax}");
        Assert.All(commands, value => Assert.True(value > 0));
    }

    private async Task ProcessAvailableAsync()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<INotificationWorkerStore>();
        var owner = Guid.NewGuid();
        while (true)
        {
            var claimed = await store.ClaimAsync(owner, 100, Lease, 8, default);
            if (claimed.Count == 0) return;
            foreach (var item in claimed)
                await store.ProcessClaimedAsync(item, Lease, RetrySchedule, 8, default);
        }
    }

    private async Task<ProducerFixture> SeedCommunityAsync()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var creator = ActiveUser(now);
        var actor = ActiveUser(now);
        var other = ActiveUser(now);
        var moderator = ActiveUser(now);
        moderator.SetRole(UserRole.Moderator, now);
        var creatorSlug = $"a2-creator-{Guid.NewGuid():N}";
        var creatorProfile = Profile(creator, "Creator ไทย", creatorSlug, now);
        var actorProfile = Profile(actor, "Actor 🙂", null, now);
        var otherProfile = Profile(other, "Other e\u0301", null, now);
        var moderatorProfile = Profile(moderator, "Moderator", null, now);
        var story = new DomainStory(
            Guid.NewGuid(), creator.Id, "A2 Story ไทย", $"a2-story-{Guid.NewGuid():N}",
            null, "th", StoryVisibility.Public, ContentRating.General, null, now);
        story.Publish(now);
        var episode = new DomainEpisode(
            Guid.NewGuid(), story.Id, "A2 Episode 🙂", $"a2-episode-{Guid.NewGuid():N}",
            1, 1, EpisodeVisibility.Public, null, now);
        episode.Publish(now);
        db.Users.AddRange(creator, actor, other, moderator);
        db.UserProfiles.AddRange(creatorProfile, actorProfile, otherProfile, moderatorProfile);
        db.Stories.Add(story);
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();
        return new ProducerFixture(
            creator, actor, other, moderator, creatorProfile, creatorSlug, story, episode);
    }

    private static User ActiveUser(DateTimeOffset now)
    {
        var user = new User(Guid.NewGuid(), now);
        user.Activate(now);
        return user;
    }

    private static UserProfile Profile(User user, string displayName, string? creatorSlug, DateTimeOffset now)
    {
        var profile = new UserProfile(Guid.NewGuid(), user.Id, displayName, now);
        if (creatorSlug is not null)
            profile.UpdateCreatorProfile(displayName, creatorSlug, now);
        return profile;
    }

    private sealed record ProducerFixture(
        User Creator,
        User Actor,
        User Other,
        User Moderator,
        UserProfile CreatorProfile,
        string CreatorSlug,
        DomainStory Story,
        DomainEpisode Episode);
}
