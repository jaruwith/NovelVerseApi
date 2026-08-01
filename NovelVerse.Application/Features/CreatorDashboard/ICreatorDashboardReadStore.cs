using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.CreatorDashboard;

public interface ICreatorDashboardReadStore
{
    Task<CreatorIdentityProjection?> GetIdentityAsync(Guid currentUserId, CancellationToken ct);
    Task<IReadOnlyList<StoryCountProjection>> GetStoryCountsAsync(Guid currentUserId, CancellationToken ct);
    Task<IReadOnlyList<EpisodeCountProjection>> GetEpisodeCountsAsync(Guid currentUserId, CancellationToken ct);
    Task<IReadOnlyList<RecentStoryItem>> GetRecentStoriesAsync(Guid currentUserId, bool draftsOnly, int limit, CancellationToken ct);
    Task<IReadOnlyList<RecentEpisodeItem>> GetRecentEpisodesAsync(Guid currentUserId, int limit, CancellationToken ct);
    Task<IReadOnlyList<AttentionProjection>> GetAttentionAsync(Guid currentUserId, int limit, CancellationToken ct);
    Task<PerformanceSessionProjection> GetPerformanceSessionsAsync(
        Guid currentUserId,
        DateTimeOffset previousStart,
        DateTimeOffset currentStart,
        DateTimeOffset currentEnd,
        CancellationToken ct);
    Task<PerformanceActiveSecondsProjection> GetPerformanceActiveSecondsAsync(
        Guid currentUserId,
        DateTimeOffset previousStart,
        DateTimeOffset currentStart,
        DateTimeOffset currentEnd,
        CancellationToken ct);
}

public sealed record CreatorIdentityProjection(
    UserStatus UserStatus,
    Guid? CreatorProfileId,
    string DisplayName,
    string? CreatorSlug,
    ModerationVisibility ProfileVisibility,
    DateTimeOffset ProfileUpdatedAt,
    long FollowerCount,
    long BookmarkCount,
    long LikeCount);

public sealed record StoryCountProjection(
    StoryType StoryType,
    StoryStatus Status,
    ModerationVisibility ModerationVisibility,
    long Count);

public sealed record EpisodeCountProjection(
    EpisodeStatus Status,
    ModerationVisibility ModerationVisibility,
    long Count);

public sealed record AttentionProjection(
    AttentionReasonCode ReasonCode,
    AttentionSeverity Severity,
    AttentionTargetType TargetType,
    Guid TargetId,
    string Title,
    AttentionAction Action,
    DateTimeOffset UpdatedAt);

public sealed record PerformanceSessionProjection(
    long CurrentQualifiedViews,
    long PreviousQualifiedViews,
    long CurrentAuthenticatedViewers,
    long CurrentAnonymousViewers,
    long PreviousAuthenticatedViewers,
    long PreviousAnonymousViewers,
    long CurrentCompletedSessions,
    long PreviousCompletedSessions);

public sealed record PerformanceActiveSecondsProjection(
    long Current,
    long Previous);
