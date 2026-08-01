using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using NovelVerse.Infrastructure.Queries;

namespace NovelVerse.Api.Tests.CreatorDashboard;

public sealed class CreatorDashboardPrivacyAndAttentionTests(
    PostgreSqlIdentityFixture fixture) : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly DateTimeOffset Now =
        new(2026, 7, 29, 12, 00, 00, TimeSpan.Zero);

    [Fact]
    public async Task CurrentRelationshipSnapshotsAndSequentialReadsRemainOwnerIsolated()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var creatorA = AddCreator(db, "Creator A");
        var creatorB = AddCreator(db, "Creator B");
        var viewerA = AddUser(db);
        var viewerB = AddUser(db);
        var storyA = AddStory(db, creatorA.UserId, "A Private Dashboard Story");
        var storyB = AddStory(db, creatorB.UserId, "B Private Dashboard Story");
        db.StoryLikes.AddRange(
            new StoryLike(Guid.NewGuid(), viewerA.Id, storyA.Id, Now),
            new StoryLike(Guid.NewGuid(), viewerB.Id, storyB.Id, Now));
        db.StoryBookmarks.AddRange(
            new StoryBookmark(Guid.NewGuid(), viewerA.Id, storyA.Id, Now),
            new StoryBookmark(Guid.NewGuid(), viewerB.Id, storyB.Id, Now));
        db.CreatorFollows.AddRange(
            new CreatorFollow(Guid.NewGuid(), viewerA.Id, creatorA.ProfileId, Now),
            new CreatorFollow(Guid.NewGuid(), viewerB.Id, creatorB.ProfileId, Now));
        await db.SaveChangesAsync();

        var dashboardA = await Read(db, creatorA.UserId);
        db.ChangeTracker.Clear();
        var dashboardB = await Read(db, creatorB.UserId);
        db.ChangeTracker.Clear();
        var dashboardAAgain = await Read(db, creatorA.UserId);

        Assert.Equal(1, dashboardA.Overview.LikeCount);
        Assert.Equal(1, dashboardA.Overview.BookmarkCount);
        Assert.Equal(1, dashboardA.Creator.FollowerCount);
        Assert.Contains(dashboardA.Content.RecentStories, item => item.StoryId == storyA.Id);
        Assert.DoesNotContain(dashboardA.Content.RecentStories, item => item.StoryId == storyB.Id);
        Assert.Contains(dashboardB.Content.RecentStories, item => item.StoryId == storyB.Id);
        Assert.DoesNotContain(dashboardB.Content.RecentStories, item => item.StoryId == storyA.Id);
        Assert.Equal(dashboardA.Overview, dashboardAAgain.Overview);

        var json = JsonSerializer.Serialize(dashboardA);
        foreach (var forbidden in new[]
                 {
                     creatorB.UserId.ToString(),
                     creatorB.ProfileId.ToString(),
                     storyB.Id.ToString(),
                     viewerA.Id.ToString(),
                     viewerB.Id.ToString(),
                     "\"viewerId\"",
                     "\"viewerKind\"",
                     "\"userId\"",
                     "\"sessionId\"",
                     "\"anonymousViewerDigest\"",
                     "ipAddress",
                     "\"likerUserId\"",
                     "followerUserId",
                     "\"activityFactId\""
                 })
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PrivacyUnlinkAndAccountDeletionLeaveDashboardSnapshotsQueryable()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var creator = AddCreator(db, "Deletion Compatible Creator");
        var viewer = AddUser(db);
        var story = AddStory(db, creator.UserId, "Deletion Compatible Story");
        db.StoryLikes.Add(new StoryLike(Guid.NewGuid(), viewer.Id, story.Id, Now));
        db.StoryBookmarks.Add(new StoryBookmark(Guid.NewGuid(), viewer.Id, story.Id, Now));
        db.CreatorFollows.Add(new CreatorFollow(Guid.NewGuid(), viewer.Id, creator.ProfileId, Now));
        await db.SaveChangesAsync();

        var before = await Read(db, creator.UserId);
        Assert.Equal((1L, 1L, 1L),
            (before.Overview.LikeCount, before.Overview.BookmarkCount, before.Creator.FollowerCount));

        var unlink = await scope.ServiceProvider
            .GetRequiredService<ISocialPrivacyService>()
            .UnlinkUserAsync(viewer.Id);
        Assert.Equal(new SocialPrivacyResult(1, 1, 0), unlink);
        await db.StoryBookmarks.Where(item => item.UserId == viewer.Id).ExecuteDeleteAsync();
        db.ChangeTracker.Clear();
        db.Users.Remove(await db.Users.SingleAsync(item => item.Id == viewer.Id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var after = await Read(db, creator.UserId);
        Assert.Equal((0L, 0L, 0L),
            (after.Overview.LikeCount, after.Overview.BookmarkCount, after.Creator.FollowerCount));
    }

    [Fact]
    public async Task HiddenProfileAndBoundedAttentionAreStableAndContainNoInternalAdvice()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var creator = AddCreator(db, "Hidden Profile Creator");
        creator.Profile.Hide(creator.UserId, Now.AddHours(-1));
        for (var index = 0; index < 12; index++)
        {
            var story = AddStory(
                db,
                creator.UserId,
                $"Hidden Attention {index:00}",
                Now.AddMinutes(index));
            story.Hide(creator.UserId, Now.AddMinutes(index));
        }
        await db.SaveChangesAsync();

        var first = await Read(db, creator.UserId);
        db.ChangeTracker.Clear();
        var second = await Read(db, creator.UserId);

        Assert.Equal(ModerationVisibility.Hidden, first.Creator.ProfileVisibility);
        Assert.False(first.Capabilities.CanViewPublicProfile);
        Assert.True(first.Capabilities.CanManageProfile);
        Assert.True(first.Capabilities.CanCreateStory);
        Assert.Equal(10, first.Attention.Items.Count);
        Assert.True(first.Attention.Truncated);
        Assert.Equal(first.Attention.Items, second.Attention.Items);
        Assert.Equal(
            first.Attention.Items.Count,
            first.Attention.Items
                .Select(item => (item.TargetId, item.ReasonCode))
                .Distinct()
                .Count());
        Assert.All(first.Attention.Items, item =>
            Assert.Equal(AttentionSeverity.Critical, item.Severity));
        var raw = JsonSerializer.Serialize(first.Attention);
        Assert.DoesNotContain("moderator", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reasonNote", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("advice", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AttentionUsesOnlyApprovedPublishingFactsAndExistingCapabilities()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var creator = AddCreator(db, "Capability Creator");
        var draftWithoutEpisode = AddStory(db, creator.UserId, "Draft Without Episode");
        var publishedWithoutPublicEpisode = AddStory(
            db, creator.UserId, "Published Without Episode", Now.AddMinutes(1));
        publishedWithoutPublicEpisode.Publish(Now.AddMinutes(1));
        var novel = AddStory(db, creator.UserId, "Incomplete Novel", Now.AddMinutes(2), StoryType.Novel);
        var comic = AddStory(db, creator.UserId, "Incomplete Comic", Now.AddMinutes(3), StoryType.Comic);
        var video = AddStory(db, creator.UserId, "Incomplete Video", Now.AddMinutes(4), StoryType.Video);
        var novelEpisode = AddEpisode(db, novel.Id, "Empty Novel Episode", Now.AddMinutes(2));
        var comicEpisode = AddEpisode(db, comic.Id, "Empty Comic Episode", Now.AddMinutes(3));
        var videoEpisode = AddEpisode(db, video.Id, "Empty Video Episode", Now.AddMinutes(4));
        await db.SaveChangesAsync();

        var dashboard = await Read(db, creator.UserId);

        Assert.Contains(dashboard.Attention.Items, item =>
            item.TargetId == draftWithoutEpisode.Id &&
            item.ReasonCode == AttentionReasonCode.DraftStoryNoEpisode &&
            item.Action == AttentionAction.AddEpisode);
        Assert.Contains(dashboard.Attention.Items, item =>
            item.TargetId == publishedWithoutPublicEpisode.Id &&
            item.ReasonCode == AttentionReasonCode.PublishedStoryNoPublicEpisode);
        foreach (var episodeId in new[] { novelEpisode.Id, comicEpisode.Id, videoEpisode.Id })
            Assert.Contains(dashboard.Attention.Items, item =>
                item.TargetId == episodeId &&
                item.ReasonCode == AttentionReasonCode.DraftEpisodeMissingContent &&
                item.Action == AttentionAction.EditEpisode);
        Assert.DoesNotContain(
            dashboard.Attention.Items,
            item => item.ReasonCode.ToString().Contains("stale", StringComparison.OrdinalIgnoreCase));
        Assert.True(dashboard.Capabilities.CanManageProfile);
        Assert.True(dashboard.Capabilities.CanCreateStory);
        Assert.Contains(dashboard.Content.RecentStories, item =>
            item.StoryId == draftWithoutEpisode.Id &&
            item.CanEdit &&
            item.CanAddEpisode &&
            !item.CanViewPublic);
    }

    private static Creator AddCreator(NovelVerseDbContext db, string name)
    {
        var user = AddUser(db);
        var profile = new UserProfile(Guid.NewGuid(), user.Id, name, Now);
        profile.UpdateCreatorProfile(name, $"privacy-{Guid.NewGuid():N}", Now);
        db.UserProfiles.Add(profile);
        return new Creator(user.Id, profile.Id, profile);
    }

    private static User AddUser(NovelVerseDbContext db)
    {
        var user = new User(Guid.NewGuid(), Now);
        user.Activate(Now);
        db.Users.Add(user);
        return user;
    }

    private static NovelVerse.Domain.Entities.Story AddStory(
        NovelVerseDbContext db,
        Guid ownerId,
        string title,
        DateTimeOffset? createdAt = null,
        StoryType storyType = StoryType.Novel)
    {
        var story = new NovelVerse.Domain.Entities.Story(
            Guid.NewGuid(), ownerId, title, $"privacy-{Guid.NewGuid():N}",
            "Privacy test", "en", StoryVisibility.Public, ContentRating.General,
            null, createdAt ?? Now, storyType);
        db.Stories.Add(story);
        return story;
    }

    private static NovelVerse.Domain.Entities.Episode AddEpisode(
        NovelVerseDbContext db,
        Guid storyId,
        string title,
        DateTimeOffset createdAt)
    {
        var episode = new NovelVerse.Domain.Entities.Episode(
            Guid.NewGuid(), storyId, title, $"privacy-{Guid.NewGuid():N}",
            1, 1, EpisodeVisibility.Public, null, createdAt);
        db.Episodes.Add(episode);
        return episode;
    }

    private static Task<CreatorDashboardResponse> Read(
        NovelVerseDbContext db,
        Guid ownerId) =>
        new GetCreatorDashboardQueryHandler(
                new CreatorDashboardReadStore(db),
                new FixedTimeProvider(Now))
            .HandleAsync(new GetCreatorDashboardQuery(ownerId), default);

    private sealed record Creator(Guid UserId, Guid ProfileId, UserProfile Profile);
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
