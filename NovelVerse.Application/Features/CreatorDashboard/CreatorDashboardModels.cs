using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.CreatorDashboard;

public sealed record CreatorDashboardResponse(
    DateTimeOffset GeneratedAt,
    DashboardPeriod Period,
    CreatorSummary Creator,
    CreatorOverview Overview,
    CreatorPerformance Performance,
    CreatorContent Content,
    CreatorAttention Attention,
    Capabilities Capabilities);

public sealed record DashboardPeriod(
    DashboardPeriodKind Kind,
    DateOnly CurrentStartInclusive,
    DateOnly CurrentEndExclusive,
    DateOnly PreviousStartInclusive,
    DateOnly PreviousEndExclusive,
    int Days);

public sealed record CreatorSummary(
    Guid? CreatorProfileId,
    string DisplayName,
    string? CreatorSlug,
    CreatorEligibility Eligibility,
    ModerationVisibility ProfileVisibility,
    long FollowerCount);

public sealed record CreatorOverview(
    EntityCounts Stories,
    StoryTypeCounts StoriesByType,
    StoryStatusCounts StoriesByStatus,
    long HiddenStories,
    EntityCounts Episodes,
    EpisodeStatusCounts EpisodesByStatus,
    long HiddenEpisodes,
    long BookmarkCount,
    long LikeCount);

public sealed record EntityCounts(long Total);
public sealed record StoryTypeCounts(long Novel, long Comic, long Video);
public sealed record StoryStatusCounts(long Draft, long Published, long Archived);
public sealed record EpisodeStatusCounts(long Draft, long Published, long Archived);

public sealed record CreatorPerformance(
    PerformanceAvailability Availability,
    PerformanceSuppression Suppression,
    MetricComparison<long> QualifiedViews,
    MetricComparison<long> UniqueViewers,
    MetricComparison<long> ActiveReadSeconds,
    MetricComparison<long> CompletedSessions,
    MetricComparison<decimal> CompletionRate);

public sealed record PerformanceSuppression(
    PerformanceSuppressionReason Reason,
    int Threshold);

public sealed record MetricComparison<T>(
    MetricValue<T> Current,
    MetricValue<T> Previous,
    T? AbsoluteChange,
    decimal? PercentageChange)
    where T : struct;

public sealed record MetricValue<T>(T? Value, bool Suppressed)
    where T : struct;

public sealed record CreatorContent(
    IReadOnlyList<RecentStoryItem> RecentStories,
    IReadOnlyList<RecentStoryItem> RecentDrafts,
    IReadOnlyList<RecentEpisodeItem> RecentEpisodes);

public sealed record RecentStoryItem(
    Guid StoryId,
    string Title,
    string Slug,
    StoryType StoryType,
    StoryStatus Status,
    StoryVisibility Visibility,
    ModerationVisibility ModerationVisibility,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt,
    long PublishedEpisodeCount,
    bool CanEdit,
    bool CanAddEpisode,
    bool CanViewPublic);

public sealed record RecentEpisodeItem(
    Guid EpisodeId,
    Guid StoryId,
    string StoryTitle,
    string Title,
    string Slug,
    int EpisodeNumber,
    StoryType StoryType,
    EpisodeStatus Status,
    EpisodeVisibility Visibility,
    ModerationVisibility ModerationVisibility,
    ContentReadiness ContentReadiness,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PublishedAt,
    bool CanEdit,
    bool CanViewPublic);

public sealed record CreatorAttention(
    IReadOnlyList<AttentionItem> Items,
    bool Truncated);

public sealed record AttentionItem(
    AttentionReasonCode ReasonCode,
    AttentionSeverity Severity,
    AttentionTargetType TargetType,
    Guid? TargetId,
    string Title,
    AttentionAction Action);

public sealed record Capabilities(
    bool CanManageProfile,
    bool CanCreateStory,
    bool CanViewPublicProfile);

public enum DashboardPeriodKind { CompleteUtcDays }
public enum CreatorEligibility { Eligible, ProfileIncomplete }
public enum PerformanceAvailability { Available, NoActivity, Suppressed }
public enum PerformanceSuppressionReason { None, SmallCell }
public enum ContentReadiness { Ready, MissingRequiredContent }
public enum AttentionReasonCode
{
    CreatorProfileIncomplete,
    CreatorProfileHidden,
    StoryHidden,
    EpisodeHidden,
    PublishedStoryNoPublicEpisode,
    DraftStoryNoEpisode,
    DraftEpisodeMissingContent
}
public enum AttentionSeverity { Info = 1, Warning = 2, Critical = 3 }
public enum AttentionTargetType { Story, Episode, CreatorProfile }
public enum AttentionAction { ManageProfile, ManageStory, AddEpisode, EditEpisode }
