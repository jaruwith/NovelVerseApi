using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Api.Tests.Moderation;

public sealed class ModerationDomainTests
{
    [Fact]
    public void ReportWorkflow_IsDeterministicAndTerminal()
    {
        var now = DateTimeOffset.UtcNow;
        var report = new ModerationReport(Guid.NewGuid(), Guid.NewGuid(), ModerationTargetType.Story,
            Guid.NewGuid(), ModerationReason.Spam, "  plain text  ", now);
        Assert.Equal("plain text", report.Comment);
        var moderator = Guid.NewGuid();
        report.StartReview(moderator, now.AddSeconds(1));
        report.Resolve(moderator, ModerationReportStatus.ActionTaken, " done ", now.AddSeconds(2));
        Assert.Equal(ModerationReportStatus.ActionTaken, report.Status);
        Assert.Equal("done", report.ResolutionNote);
        Assert.Throws<ModerationStateConflictException>(() =>
            report.Resolve(moderator, ModerationReportStatus.Dismissed, null, now.AddSeconds(3)));
    }

    [Fact]
    public void StoryHideAndRestore_AreReversibleTouchUpdatedAtAndRejectDuplicates()
    {
        var created = DateTimeOffset.UtcNow.AddMinutes(-5);
        var moderator = Guid.NewGuid();
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), Guid.NewGuid(), "Title", "title", "synopsis", "th",
            StoryVisibility.Public, ContentRating.General, null, created);
        var hidden = DateTimeOffset.UtcNow;
        story.Hide(moderator, hidden);
        Assert.Equal(ModerationVisibility.Hidden, story.ModerationVisibility);
        Assert.Equal(hidden, story.UpdatedAt);
        Assert.Throws<ModerationStateConflictException>(() => story.Hide(moderator, hidden));
        var restored = hidden.AddSeconds(1);
        story.RestoreVisibility(moderator, restored);
        Assert.Equal(ModerationVisibility.Visible, story.ModerationVisibility);
        Assert.Equal(restored, story.UpdatedAt);
    }

    [Fact]
    public void EpisodeHideAndRestore_AreReversibleAndRejectDuplicates()
    {
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), Guid.NewGuid(), "Title", "title", "synopsis", "th",
            StoryVisibility.Public, ContentRating.General, null, DateTimeOffset.UtcNow);
        var episode = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), story.Id, "Episode", "episode", 1, 1,
            EpisodeVisibility.Public, null, DateTimeOffset.UtcNow);
        var moderator = Guid.NewGuid();
        episode.Hide(moderator, DateTimeOffset.UtcNow);
        Assert.Equal(ModerationVisibility.Hidden, episode.ModerationVisibility);
        Assert.Throws<ModerationStateConflictException>(() => episode.Hide(moderator, DateTimeOffset.UtcNow));
        episode.RestoreVisibility(moderator, DateTimeOffset.UtcNow);
        Assert.Equal(ModerationVisibility.Visible, episode.ModerationVisibility);
    }

    [Fact]
    public void UserProfileModeration_DoesNotChangeUserAuthenticationStatus()
    {
        var now = DateTimeOffset.UtcNow;
        var user = new User(Guid.NewGuid(), now);
        var profile = new UserProfile(Guid.NewGuid(), user.Id, "Creator", now);
        profile.Hide(Guid.NewGuid(), now.AddSeconds(1));
        Assert.Equal(UserStatus.PendingLegalAcceptance, user.Status);
        Assert.Equal(ModerationVisibility.Hidden, profile.ModerationVisibility);
    }
}
