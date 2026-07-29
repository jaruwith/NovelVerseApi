using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class EngagementDailyViewer
{
    private EngagementDailyViewer() { AnonymousViewerDigest = string.Empty; }
    public EngagementDailyViewer(Guid id, DateOnly date, EngagementTargetType targetType,
        Guid storyId, Guid? episodeId, EngagementViewerKind viewerKind, Guid? userId,
        string? digest, DateTimeOffset now)
    { Id=id; Date=date; TargetType=targetType; StoryId=storyId; EpisodeId=episodeId;
      ViewerKind=viewerKind; UserId=userId; AnonymousViewerDigest=digest; FirstViewedAt=CreatedAt=now; }
    public Guid Id { get; private set; } public DateOnly Date { get; private set; }
    public EngagementTargetType TargetType { get; private set; } public Guid StoryId { get; private set; }
    public Guid? EpisodeId { get; private set; } public EngagementViewerKind ViewerKind { get; private set; }
    public Guid? UserId { get; private set; } public string? AnonymousViewerDigest { get; private set; }
    public DateTimeOffset FirstViewedAt { get; private set; } public DateTimeOffset CreatedAt { get; private set; }
}

public sealed class StoryEngagementDaily
{
    private StoryEngagementDaily() { }
    public StoryEngagementDaily(DateOnly date, Guid storyId, DateTimeOffset now)
    { Date=date; StoryId=storyId; CreatedAt=UpdatedAt=now; }
    public DateOnly Date { get; private set; } public Guid StoryId { get; private set; }
    public long StoryViewCount { get; private set; } public long StoryUniqueViewerCount { get; private set; }
    public long EpisodeSessionStarts { get; private set; } public long QualifiedEpisodeViews { get; private set; }
    public long EpisodeUniqueViewers { get; private set; } public long AcceptedActiveSeconds { get; private set; }
    public long CompletionCount { get; private set; } public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public void Start(bool storyTarget, bool countedView, bool unique, DateTimeOffset now)
    {
      if (storyTarget) { if (countedView) StoryViewCount++; if (unique) StoryUniqueViewerCount++; }
      else { EpisodeSessionStarts++; if (unique) EpisodeUniqueViewers++; }
      UpdatedAt=now;
    }
    public void Activity(int seconds, bool qualified, bool completed, DateTimeOffset now)
    { AcceptedActiveSeconds += seconds; if(qualified) QualifiedEpisodeViews++; if(completed) CompletionCount++; UpdatedAt=now; }
}

public sealed class EpisodeEngagementDaily
{
    private EpisodeEngagementDaily() { }
    public EpisodeEngagementDaily(DateOnly date, Guid episodeId, Guid storyId, DateTimeOffset now)
    { Date=date; EpisodeId=episodeId; StoryId=storyId; CreatedAt=UpdatedAt=now; }
    public DateOnly Date { get; private set; } public Guid EpisodeId { get; private set; }
    public Guid StoryId { get; private set; } public long SessionStarts { get; private set; }
    public long QualifiedViews { get; private set; } public long UniqueViewers { get; private set; }
    public long AcceptedActiveSeconds { get; private set; } public long CompletionCount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } public DateTimeOffset UpdatedAt { get; private set; }
    public void Start(bool unique, DateTimeOffset now) { SessionStarts++; if(unique) UniqueViewers++; UpdatedAt=now; }
    public void Activity(int seconds, bool qualified, bool completed, DateTimeOffset now)
    { AcceptedActiveSeconds+=seconds; if(qualified) QualifiedViews++; if(completed) CompletionCount++; UpdatedAt=now; }
}
