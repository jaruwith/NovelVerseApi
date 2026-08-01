using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;
using NovelVerse.Infrastructure.Queries;

namespace NovelVerse.Api.Tests.CreatorDashboard;

public sealed class CreatorDashboardMetricSemanticsTests(
    PostgreSqlIdentityFixture fixture) : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 7, 29, 13, 45, 00, TimeSpan.Zero);
    private static readonly DateTimeOffset CurrentStart =
        new(2026, 7, 22, 00, 00, 00, TimeSpan.Zero);
    private static readonly DateTimeOffset PreviousStart =
        new(2026, 7, 15, 00, 00, 00, TimeSpan.Zero);
    private static readonly DateTimeOffset CurrentEnd =
        new(2026, 7, 29, 00, 00, 00, TimeSpan.Zero);

    [Fact]
    public async Task FixedUtcPeriodsUseEndExclusiveBoundariesAndExactAcceptedFacts()
    {
        var owner = await CreateCreator();
        var viewers = await CreateUsers(6);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var content = AddPublishedContent(db, owner.UserId, StoryType.Novel, CurrentStart.AddDays(-20));

        // Five current viewers, including the exact current start boundary.
        for (var index = 0; index < 5; index++)
            AddSession(db, content, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                CurrentStart.AddHours(index), seconds: 10, completed: index < 3);
        // A repeated viewer is another qualified view but not another unique viewer.
        AddSession(db, content, EngagementViewerKind.Authenticated, viewers[0].Id, null,
            CurrentStart.AddHours(6), seconds: 10);

        // Five previous viewers. The first is exactly previous start and the
        // final event is immediately before the current boundary.
        for (var index = 0; index < 4; index++)
            AddSession(db, content, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                PreviousStart.AddHours(index), seconds: 20, completed: index < 2);
        AddSession(db, content, EngagementViewerKind.Authenticated, viewers[4].Id, null,
            CurrentStart.AddTicks(-1), seconds: 20);

        AddSession(db, content, EngagementViewerKind.Authenticated, viewers[5].Id, null,
            PreviousStart.AddTicks(-1), seconds: 500, completed: true);
        AddSession(db, content, EngagementViewerKind.Authenticated, viewers[5].Id, null,
            CurrentEnd, seconds: 500, completed: true);
        AddSession(db, content, EngagementViewerKind.Authenticated, viewers[5].Id, null,
            CurrentStart.AddDays(1), seconds: 500, completed: true, qualified: false);

        // This session crosses both period boundaries. Its persisted session
        // total includes all three accepted facts, but only the fact inside the
        // qualified session's current period contributes to the dashboard.
        AddBoundaryCrossingSession(db, content, viewers[5].Id);
        await db.SaveChangesAsync();

        var dashboard = await Read(db, owner.UserId, FixedNow);

        Assert.Equal(FixedNow, dashboard.GeneratedAt);
        Assert.Equal(new DateOnly(2026, 7, 22), dashboard.Period.CurrentStartInclusive);
        Assert.Equal(new DateOnly(2026, 7, 29), dashboard.Period.CurrentEndExclusive);
        Assert.Equal(new DateOnly(2026, 7, 15), dashboard.Period.PreviousStartInclusive);
        Assert.Equal(new DateOnly(2026, 7, 22), dashboard.Period.PreviousEndExclusive);
        Assert.Equal(7, dashboard.Period.Days);
        Assert.Equal(7, dashboard.Period.CurrentEndExclusive.DayNumber -
                        dashboard.Period.CurrentStartInclusive.DayNumber);
        Assert.Equal(
            dashboard.Period.CurrentStartInclusive,
            dashboard.Period.PreviousEndExclusive);

        Assert.Equal(7, dashboard.Performance.QualifiedViews.Current.Value);
        Assert.Equal(5, dashboard.Performance.QualifiedViews.Previous.Value);
        Assert.Equal(6, dashboard.Performance.UniqueViewers.Current.Value);
        Assert.Equal(5, dashboard.Performance.UniqueViewers.Previous.Value);
        Assert.Equal(70, dashboard.Performance.ActiveReadSeconds.Current.Value);
        Assert.Equal(100, dashboard.Performance.ActiveReadSeconds.Previous.Value);
        Assert.Equal(3, dashboard.Performance.CompletedSessions.Current.Value);
        Assert.Equal(2, dashboard.Performance.CompletedSessions.Previous.Value);
        Assert.Equal(3m / 7m, dashboard.Performance.CompletionRate.Current.Value);
        Assert.Equal(2m / 5m, dashboard.Performance.CompletionRate.Previous.Value);
    }

    [Fact]
    public async Task EquivalentOffsetAndUtcClocksProduceIdenticalUtcAggregationBoundaries()
    {
        var owner = await CreateCreator();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var utc = new DateTimeOffset(2026, 11, 1, 6, 30, 00, TimeSpan.Zero);
        var sameInstantAcrossDstBoundary = utc.ToOffset(TimeSpan.FromHours(-5));

        var first = await Read(db, owner.UserId, utc);
        var second = await Read(db, owner.UserId, sameInstantAcrossDstBoundary);

        Assert.Equal(utc, first.GeneratedAt);
        Assert.Equal(utc, second.GeneratedAt);
        Assert.Equal(first.Period, second.Period);
        Assert.Equal(DashboardPeriodKind.CompleteUtcDays, first.Period.Kind);
    }

    [Theory]
    [InlineData(0, PerformanceAvailability.NoActivity, false)]
    [InlineData(1, PerformanceAvailability.Suppressed, true)]
    [InlineData(4, PerformanceAvailability.Suppressed, true)]
    [InlineData(5, PerformanceAvailability.Available, false)]
    public async Task SmallCellThresholdSuppressesTheCompletePerformanceGroup(
        int viewerCount,
        PerformanceAvailability expected,
        bool suppressed)
    {
        var owner = await CreateCreator();
        var viewers = await CreateUsers(viewerCount);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var content = AddPublishedContent(db, owner.UserId, StoryType.Novel, CurrentStart.AddDays(-1));
        for (var index = 0; index < viewerCount; index++)
            AddSession(db, content, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                CurrentStart.AddHours(index), seconds: 30, completed: true);
        await db.SaveChangesAsync();

        var performance = (await Read(db, owner.UserId, FixedNow)).Performance;

        Assert.Equal(expected, performance.Availability);
        Assert.Equal(suppressed, performance.QualifiedViews.Current.Suppressed);
        Assert.Equal(suppressed, performance.UniqueViewers.Current.Suppressed);
        Assert.Equal(suppressed, performance.ActiveReadSeconds.Current.Suppressed);
        Assert.Equal(suppressed, performance.CompletedSessions.Current.Suppressed);
        Assert.Equal(suppressed, performance.CompletionRate.Current.Suppressed);
        if (suppressed)
        {
            Assert.Null(performance.QualifiedViews.Current.Value);
            Assert.Null(performance.UniqueViewers.Previous.Value);
            Assert.Null(performance.ActiveReadSeconds.AbsoluteChange);
            Assert.Null(performance.CompletedSessions.PercentageChange);
            Assert.Null(performance.CompletionRate.Current.Value);
            Assert.Equal(PerformanceSuppressionReason.SmallCell, performance.Suppression.Reason);
            Assert.Equal(5, performance.Suppression.Threshold);
        }
        else
        {
            Assert.Equal(viewerCount, performance.QualifiedViews.Current.Value);
            Assert.Equal(viewerCount, performance.UniqueViewers.Current.Value);
            Assert.Equal(0, performance.QualifiedViews.Previous.Value);
            Assert.Equal(PerformanceSuppressionReason.None, performance.Suppression.Reason);
        }
    }

    [Fact]
    public async Task SuppressedPreviousPeriodCannotBeDifferencedFromAvailableCurrentPeriod()
    {
        var owner = await CreateCreator();
        var viewers = await CreateUsers(5);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var content = AddPublishedContent(db, owner.UserId, StoryType.Novel, PreviousStart);
        for (var index = 0; index < 5; index++)
            AddSession(db, content, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                CurrentStart.AddHours(index), seconds: 10);
        for (var index = 0; index < 3; index++)
            AddSession(db, content, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                PreviousStart.AddHours(index), seconds: 10);
        await db.SaveChangesAsync();

        var performance = (await Read(db, owner.UserId, FixedNow)).Performance;

        Assert.Equal(PerformanceAvailability.Suppressed, performance.Availability);
        foreach (var value in new[]
                 {
                     performance.QualifiedViews,
                     performance.UniqueViewers,
                     performance.ActiveReadSeconds,
                     performance.CompletedSessions
                 })
        {
            Assert.Null(value.Current.Value);
            Assert.Null(value.Previous.Value);
            Assert.Null(value.AbsoluteChange);
            Assert.Null(value.PercentageChange);
        }
        Assert.Null(performance.CompletionRate.Current.Value);
        Assert.Null(performance.CompletionRate.Previous.Value);
        Assert.Null(performance.CompletionRate.AbsoluteChange);
        Assert.Null(performance.CompletionRate.PercentageChange);
    }

    [Fact]
    public async Task OwnerSelfActivityIsExcludedWhileAnonymousAndOtherViewersRemain()
    {
        var owner = await CreateCreator();
        var otherCreator = await CreateCreator();
        var viewers = await CreateUsers(4);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var owned = AddPublishedContent(db, owner.UserId, StoryType.Novel, CurrentStart);
        var otherOwned = AddPublishedContent(db, otherCreator.UserId, StoryType.Comic, CurrentStart);

        for (var index = 0; index < 4; index++)
            AddSession(db, owned, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                CurrentStart.AddHours(index), seconds: 10, completed: true);
        AddSession(db, owned, EngagementViewerKind.Anonymous, null, "privacy-safe-digest",
            CurrentStart.AddHours(5), seconds: 20, completed: true);
        AddSession(db, owned, EngagementViewerKind.Authenticated, owner.UserId, null,
            CurrentStart.AddHours(6), seconds: 500, completed: true);

        // The first creator is an ordinary authenticated viewer of content
        // owned by the second creator.
        var otherViewers = await CreateUsers(4, db);
        AddSession(db, otherOwned, EngagementViewerKind.Authenticated, owner.UserId, null,
            CurrentStart.AddHours(1), seconds: 15, completed: true);
        for (var index = 0; index < 4; index++)
            AddSession(db, otherOwned, EngagementViewerKind.Authenticated, otherViewers[index].Id, null,
                CurrentStart.AddHours(index + 2), seconds: 15);
        await db.SaveChangesAsync();

        var ownerPerformance = (await Read(db, owner.UserId, FixedNow)).Performance;
        var otherPerformance = (await Read(db, otherCreator.UserId, FixedNow)).Performance;

        Assert.Equal(5, ownerPerformance.QualifiedViews.Current.Value);
        Assert.Equal(5, ownerPerformance.UniqueViewers.Current.Value);
        Assert.Equal(60, ownerPerformance.ActiveReadSeconds.Current.Value);
        Assert.Equal(5, ownerPerformance.CompletedSessions.Current.Value);
        Assert.Equal(5, otherPerformance.QualifiedViews.Current.Value);
        Assert.Equal(5, otherPerformance.UniqueViewers.Current.Value);
        Assert.Equal(75, otherPerformance.ActiveReadSeconds.Current.Value);
    }

    [Fact]
    public async Task MixedContentCompletionAndLifecycleRulesUseOnlyCurrentOwnedNonDeletedContent()
    {
        var owner = await CreateCreator();
        var viewers = await CreateUsers(5);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var novel = AddPublishedContent(db, owner.UserId, StoryType.Novel, CurrentStart);
        var comic = AddPublishedContent(db, owner.UserId, StoryType.Comic, CurrentStart.AddHours(1));
        var video = AddPublishedContent(db, owner.UserId, StoryType.Video, CurrentStart.AddHours(2));
        novel.Story.Hide(owner.UserId, CurrentStart.AddHours(3));
        novel.Episode.Hide(owner.UserId, CurrentStart.AddHours(3));
        comic.Story.Archive(CurrentStart.AddHours(4));
        video.Story.Delete(CurrentStart.AddHours(5));

        for (var index = 0; index < 5; index++)
        {
            AddSession(db, novel, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                CurrentStart.AddDays(1).AddMinutes(index), seconds: 10, completed: true);
            AddSession(db, comic, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                CurrentStart.AddDays(2).AddMinutes(index), seconds: 20, completed: index < 2);
            AddSession(db, video, EngagementViewerKind.Authenticated, viewers[index].Id, null,
                CurrentStart.AddDays(3).AddMinutes(index), seconds: 100, completed: true);
        }
        await db.SaveChangesAsync();

        var dashboard = await Read(db, owner.UserId, FixedNow);

        Assert.Equal(2, dashboard.Overview.Stories.Total);
        Assert.Equal(2, dashboard.Overview.Episodes.Total);
        Assert.Equal(10, dashboard.Performance.QualifiedViews.Current.Value);
        Assert.Equal(5, dashboard.Performance.UniqueViewers.Current.Value);
        Assert.Equal(150, dashboard.Performance.ActiveReadSeconds.Current.Value);
        Assert.Equal(7, dashboard.Performance.CompletedSessions.Current.Value);
        Assert.Contains(dashboard.Content.RecentStories, item =>
            item.StoryId == novel.Story.Id &&
            item.ModerationVisibility == ModerationVisibility.Hidden &&
            !item.CanViewPublic);
        Assert.Contains(dashboard.Content.RecentStories, item =>
            item.StoryId == comic.Story.Id &&
            item.Status == StoryStatus.Archived &&
            item.CanEdit &&
            item.CanAddEpisode &&
            !item.CanViewPublic);
        Assert.DoesNotContain(dashboard.Content.RecentStories, item =>
            item.StoryId == video.Story.Id || item.Title == video.Story.Title);
        Assert.Contains(dashboard.Content.RecentEpisodes, item =>
            item.EpisodeId == novel.Episode.Id &&
            item.ModerationVisibility == ModerationVisibility.Hidden &&
            !item.CanViewPublic);
        Assert.DoesNotContain(dashboard.Content.RecentEpisodes, item =>
            item.EpisodeId == video.Episode.Id);
    }

    private async Task<Creator> CreateCreator()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = FixedNow.AddDays(-30);
        var user = new User(Guid.NewGuid(), now);
        user.Activate(now);
        var profile = new UserProfile(Guid.NewGuid(), user.Id, "Metric Creator", now);
        profile.UpdateCreatorProfile("Metric Creator", $"metric-{Guid.NewGuid():N}", now);
        db.Users.Add(user);
        db.UserProfiles.Add(profile);
        await db.SaveChangesAsync();
        return new Creator(user.Id, profile.Id);
    }

    private async Task<User[]> CreateUsers(int count)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await CreateUsers(count, scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>());
    }

    private static async Task<User[]> CreateUsers(int count, NovelVerseDbContext db)
    {
        var users = Enumerable.Range(0, count)
            .Select(_ =>
            {
                var user = new User(Guid.NewGuid(), FixedNow.AddDays(-30));
                user.Activate(FixedNow.AddDays(-30));
                return user;
            })
            .ToArray();
        db.Users.AddRange(users);
        await db.SaveChangesAsync();
        return users;
    }

    private static Content AddPublishedContent(
        NovelVerseDbContext db,
        Guid ownerId,
        StoryType type,
        DateTimeOffset createdAt)
    {
        var story = new NovelVerse.Domain.Entities.Story(
            Guid.NewGuid(), ownerId, $"{type} Story", $"metric-{Guid.NewGuid():N}",
            "Metric semantics", "en", StoryVisibility.Public, ContentRating.General,
            null, createdAt, type);
        story.Publish(createdAt);
        var episode = new NovelVerse.Domain.Entities.Episode(
            Guid.NewGuid(), story.Id, $"{type} Episode", $"metric-{Guid.NewGuid():N}",
            1, 1, EpisodeVisibility.Public, null, createdAt);
        episode.Publish(createdAt);
        db.Stories.Add(story);
        db.Episodes.Add(episode);
        return new Content(story, episode);
    }

    private static void AddSession(
        NovelVerseDbContext db,
        Content content,
        EngagementViewerKind viewerKind,
        Guid? userId,
        string? anonymousDigest,
        DateTimeOffset occurredAt,
        int seconds,
        bool completed = false,
        bool qualified = true)
    {
        var session = new EngagementSession(
            Guid.NewGuid(), EngagementTargetType.Episode, content.Story.Id,
            content.Episode.Id, content.Story.StoryType, "metric-revision",
            viewerKind, userId, anonymousDigest, Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"),
            occurredAt, countedView: true);
        if (qualified)
            session.Accept(seconds, completed ? 1m : 0.5m, qualify: true, complete: completed, occurredAt);
        db.EngagementSessions.Add(session);
        db.EngagementActivityFacts.Add(new EngagementActivityFact(
            Guid.NewGuid(), session.Id, 1, Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"), EngagementActivityType.Progress,
            seconds, completed ? 1m : 0.5m, qualifiedTransition: qualified,
            completionTransition: completed, occurredAt));
    }

    private static void AddBoundaryCrossingSession(
        NovelVerseDbContext db,
        Content content,
        Guid viewerId)
    {
        var beforeCurrent = CurrentStart.AddMinutes(-1);
        var session = new EngagementSession(
            Guid.NewGuid(), EngagementTargetType.Episode, content.Story.Id,
            content.Episode.Id, content.Story.StoryType, "metric-revision",
            EngagementViewerKind.Authenticated, viewerId, null,
            Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"), beforeCurrent, countedView: true);
        session.Accept(100, 0.2m, qualify: false, complete: false, beforeCurrent);
        session.Accept(10, 0.5m, qualify: true, complete: false, CurrentStart);
        session.Accept(200, 0.7m, qualify: false, complete: false, CurrentEnd);
        db.EngagementSessions.Add(session);
        db.EngagementActivityFacts.AddRange(
            Fact(session.Id, 1, 100, beforeCurrent, qualified: false),
            Fact(session.Id, 2, 10, CurrentStart, qualified: true),
            Fact(session.Id, 3, 200, CurrentEnd, qualified: false));
    }

    private static EngagementActivityFact Fact(
        Guid sessionId,
        int sequence,
        int seconds,
        DateTimeOffset acceptedAt,
        bool qualified) =>
        new(
            Guid.NewGuid(), sessionId, sequence, Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"), EngagementActivityType.Progress,
            seconds, 0.5m, qualifiedTransition: qualified,
            completionTransition: false, acceptedAt);

    private static Task<CreatorDashboardResponse> Read(
        NovelVerseDbContext db,
        Guid ownerId,
        DateTimeOffset now) =>
        new GetCreatorDashboardQueryHandler(
                new CreatorDashboardReadStore(db),
                new FixedTimeProvider(now))
            .HandleAsync(new GetCreatorDashboardQuery(ownerId), CancellationToken.None);

    private sealed record Creator(Guid UserId, Guid ProfileId);
    private sealed record Content(
        NovelVerse.Domain.Entities.Story Story,
        NovelVerse.Domain.Entities.Episode Episode);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
