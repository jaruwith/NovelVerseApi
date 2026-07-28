using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class EngagementSession
{
    private EngagementSession() { ClientSessionKey = StartIdempotencyKey = StartRequestHash = ContentRevision = AnonymousViewerDigest = string.Empty; }
    public EngagementSession(Guid id, EngagementTargetType targetType, Guid storyId, Guid? episodeId,
        StoryType storyType, string contentRevision, EngagementViewerKind viewerKind, Guid? userId,
        string? anonymousDigest, string clientSessionKey, string idempotencyKey, string requestHash,
        DateTimeOffset now, bool countedView)
    {
        Id = id; TargetType = targetType; StoryId = storyId; EpisodeId = episodeId;
        StoryType = storyType; ContentRevision = contentRevision; ViewerKind = viewerKind;
        UserId = userId; AnonymousViewerDigest = anonymousDigest; ClientSessionKey = clientSessionKey;
        StartIdempotencyKey = idempotencyKey; StartRequestHash = requestHash;
        StartedAt = LastActivityAt = CreatedAt = UpdatedAt = now; CountedView = countedView;
    }
    public Guid Id { get; private set; }
    public EngagementTargetType TargetType { get; private set; }
    public Guid StoryId { get; private set; }
    public Guid? EpisodeId { get; private set; }
    public StoryType StoryType { get; private set; }
    public string ContentRevision { get; private set; }
    public EngagementViewerKind ViewerKind { get; private set; }
    public Guid? UserId { get; private set; }
    public string? AnonymousViewerDigest { get; private set; }
    public string ClientSessionKey { get; private set; }
    public string StartIdempotencyKey { get; private set; }
    public string StartRequestHash { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset LastActivityAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public int AcceptedActiveSeconds { get; private set; }
    public decimal HighestAcceptedProgress { get; private set; }
    public DateTimeOffset? QualifiedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public bool CountedView { get; private set; }
    public int Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void Accept(int seconds, decimal progress, bool qualify, bool complete, DateTimeOffset now)
    {
        AcceptedActiveSeconds += seconds;
        HighestAcceptedProgress = Math.Max(HighestAcceptedProgress, progress);
        if (qualify) QualifiedAt ??= now;
        if (complete) CompletedAt ??= now;
        LastActivityAt = UpdatedAt = now; Version++;
    }
    public void Touch(DateTimeOffset now) { LastActivityAt = UpdatedAt = now; Version++; }
    public void End(DateTimeOffset now) { EndedAt ??= now; UpdatedAt = now; Version++; }
}
