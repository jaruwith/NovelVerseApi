using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.CreatorDashboard;

public sealed class GetCreatorDashboardQueryHandler(
    ICreatorDashboardReadStore readStore,
    TimeProvider timeProvider)
{
    public async Task<CreatorDashboardResponse> HandleAsync(
        GetCreatorDashboardQuery query,
        CancellationToken ct)
    {
        if (query.CurrentUserId == Guid.Empty)
            throw new UnauthorizedAccessException();

        var identity = await readStore.GetIdentityAsync(query.CurrentUserId, ct)
            ?? throw new UnauthorizedAccessException();
        if (identity.UserStatus != UserStatus.Active)
            throw new ForbiddenException("An active account is required to use creator tools.");

        var generatedAt = timeProvider.GetUtcNow().ToUniversalTime();
        var period = CreatePeriod(generatedAt);
        var completeProfile =
            identity.CreatorProfileId.HasValue &&
            !string.IsNullOrWhiteSpace(identity.DisplayName) &&
            !string.IsNullOrWhiteSpace(identity.CreatorSlug);
        var creator = new CreatorSummary(
            identity.CreatorProfileId,
            identity.DisplayName,
            identity.CreatorSlug,
            completeProfile ? CreatorEligibility.Eligible : CreatorEligibility.ProfileIncomplete,
            identity.ProfileVisibility,
            identity.FollowerCount);

        if (!completeProfile)
        {
            return new CreatorDashboardResponse(
                generatedAt,
                period,
                creator,
                EmptyOverview(identity),
                EmptyPerformance(),
                new CreatorContent([], [], []),
                new CreatorAttention(
                    [new AttentionItem(
                        AttentionReasonCode.CreatorProfileIncomplete,
                        AttentionSeverity.Critical,
                        AttentionTargetType.CreatorProfile,
                        identity.CreatorProfileId,
                        identity.DisplayName,
                        AttentionAction.ManageProfile)],
                    false),
                new Capabilities(true, false, false));
        }

        // The same scoped DbContext backs these fixed projection groups, so they
        // intentionally execute sequentially. This avoids concurrent EF use and
        // keeps the command count independent of owned content volume.
        var storyCounts = await readStore.GetStoryCountsAsync(query.CurrentUserId, ct);
        var episodeCounts = await readStore.GetEpisodeCountsAsync(query.CurrentUserId, ct);
        var recentStories = await readStore.GetRecentStoriesAsync(query.CurrentUserId, false, 5, ct);
        var recentDrafts = await readStore.GetRecentStoriesAsync(query.CurrentUserId, true, 5, ct);
        var recentEpisodes = await readStore.GetRecentEpisodesAsync(query.CurrentUserId, 5, ct);
        var attentionRows = await readStore.GetAttentionAsync(query.CurrentUserId, 11, ct);

        var currentStart = AtUtcMidnight(period.CurrentStartInclusive);
        var currentEnd = AtUtcMidnight(period.CurrentEndExclusive);
        var previousStart = AtUtcMidnight(period.PreviousStartInclusive);
        var sessions = await readStore.GetPerformanceSessionsAsync(
            query.CurrentUserId, previousStart, currentStart, currentEnd, ct);
        var activeSeconds = await readStore.GetPerformanceActiveSecondsAsync(
            query.CurrentUserId, previousStart, currentStart, currentEnd, ct);

        var allAttentionRows = identity.ProfileVisibility == ModerationVisibility.Hidden
            ? attentionRows.Append(new AttentionProjection(
                    AttentionReasonCode.CreatorProfileHidden,
                    AttentionSeverity.Critical,
                    AttentionTargetType.CreatorProfile,
                    identity.CreatorProfileId!.Value,
                    identity.DisplayName,
                    AttentionAction.ManageProfile,
                    identity.ProfileUpdatedAt))
            : attentionRows;
        var attention = allAttentionRows
            .OrderByDescending(item => item.Severity)
            .ThenByDescending(item => item.UpdatedAt)
            .ThenBy(item => item.TargetId)
            .Select(ToAttentionItem)
            .Take(10)
            .ToArray();

        return new CreatorDashboardResponse(
            generatedAt,
            period,
            creator,
            CreateOverview(identity, storyCounts, episodeCounts),
            CreatePerformance(sessions, activeSeconds),
            new CreatorContent(recentStories, recentDrafts, recentEpisodes),
            new CreatorAttention(attention, attentionRows.Count + (identity.ProfileVisibility == ModerationVisibility.Hidden ? 1 : 0) > 10),
            new Capabilities(
                CanManageProfile: true,
                CanCreateStory: true,
                CanViewPublicProfile: identity.ProfileVisibility == ModerationVisibility.Visible));
    }

    private static DashboardPeriod CreatePeriod(DateTimeOffset now)
    {
        var currentEnd = DateOnly.FromDateTime(now.UtcDateTime);
        var currentStart = currentEnd.AddDays(-7);
        return new DashboardPeriod(
            DashboardPeriodKind.CompleteUtcDays,
            currentStart,
            currentEnd,
            currentStart.AddDays(-7),
            currentStart,
            7);
    }

    private static DateTimeOffset AtUtcMidnight(DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static CreatorOverview EmptyOverview(CreatorIdentityProjection identity) =>
        new(
            new EntityCounts(0),
            new StoryTypeCounts(0, 0, 0),
            new StoryStatusCounts(0, 0, 0),
            0,
            new EntityCounts(0),
            new EpisodeStatusCounts(0, 0, 0),
            0,
            identity.BookmarkCount,
            identity.LikeCount);

    private static CreatorOverview CreateOverview(
        CreatorIdentityProjection identity,
        IReadOnlyList<StoryCountProjection> stories,
        IReadOnlyList<EpisodeCountProjection> episodes) =>
        new(
            new EntityCounts(stories.Sum(x => x.Count)),
            new StoryTypeCounts(
                stories.Where(x => x.StoryType == StoryType.Novel).Sum(x => x.Count),
                stories.Where(x => x.StoryType == StoryType.Comic).Sum(x => x.Count),
                stories.Where(x => x.StoryType == StoryType.Video).Sum(x => x.Count)),
            new StoryStatusCounts(
                stories.Where(x => x.Status == StoryStatus.Draft).Sum(x => x.Count),
                stories.Where(x => x.Status == StoryStatus.Published).Sum(x => x.Count),
                stories.Where(x => x.Status == StoryStatus.Archived).Sum(x => x.Count)),
            stories.Where(x => x.ModerationVisibility == ModerationVisibility.Hidden).Sum(x => x.Count),
            new EntityCounts(episodes.Sum(x => x.Count)),
            new EpisodeStatusCounts(
                episodes.Where(x => x.Status == EpisodeStatus.Draft).Sum(x => x.Count),
                episodes.Where(x => x.Status == EpisodeStatus.Published).Sum(x => x.Count),
                episodes.Where(x => x.Status == EpisodeStatus.Archived).Sum(x => x.Count)),
            episodes.Where(x => x.ModerationVisibility == ModerationVisibility.Hidden).Sum(x => x.Count),
            identity.BookmarkCount,
            identity.LikeCount);

    private static CreatorPerformance EmptyPerformance() =>
        new(
            PerformanceAvailability.NoActivity,
            new PerformanceSuppression(PerformanceSuppressionReason.None, 5),
            EmptyLongMetric(),
            EmptyLongMetric(),
            EmptyLongMetric(),
            EmptyLongMetric(),
            EmptyDecimalMetric());

    private static CreatorPerformance CreatePerformance(
        PerformanceSessionProjection sessions,
        PerformanceActiveSecondsProjection activeSeconds)
    {
        var currentUnique = sessions.CurrentAuthenticatedViewers + sessions.CurrentAnonymousViewers;
        var previousUnique = sessions.PreviousAuthenticatedViewers + sessions.PreviousAnonymousViewers;
        var suppressed = IsSmallCell(currentUnique) || IsSmallCell(previousUnique);
        if (suppressed)
        {
            return new CreatorPerformance(
                PerformanceAvailability.Suppressed,
                new PerformanceSuppression(PerformanceSuppressionReason.SmallCell, 5),
                SuppressedLongMetric(),
                SuppressedLongMetric(),
                SuppressedLongMetric(),
                SuppressedLongMetric(),
                SuppressedDecimalMetric());
        }

        var currentRate = Rate(sessions.CurrentCompletedSessions, sessions.CurrentQualifiedViews);
        var previousRate = Rate(sessions.PreviousCompletedSessions, sessions.PreviousQualifiedViews);
        return new CreatorPerformance(
            currentUnique == 0 ? PerformanceAvailability.NoActivity : PerformanceAvailability.Available,
            new PerformanceSuppression(PerformanceSuppressionReason.None, 5),
            Compare(sessions.CurrentQualifiedViews, sessions.PreviousQualifiedViews),
            Compare(currentUnique, previousUnique),
            Compare(activeSeconds.Current, activeSeconds.Previous),
            Compare(sessions.CurrentCompletedSessions, sessions.PreviousCompletedSessions),
            CompareRates(currentRate, previousRate));
    }

    private static bool IsSmallCell(long value) => value is > 0 and < 5;
    private static decimal? Rate(long completed, long qualified) =>
        qualified == 0 ? null : decimal.Divide(completed, qualified);

    private static MetricComparison<long> Compare(long current, long previous) =>
        new(
            new MetricValue<long>(current, false),
            new MetricValue<long>(previous, false),
            current - previous,
            previous == 0 ? null : decimal.Divide(current - previous, previous));

    private static MetricComparison<decimal> CompareRates(decimal? current, decimal? previous) =>
        new(
            new MetricValue<decimal>(current, false),
            new MetricValue<decimal>(previous, false),
            current.HasValue && previous.HasValue ? current.Value - previous.Value : null,
            current.HasValue && previous is not null and not 0
                ? decimal.Divide(current.Value - previous.Value, previous.Value)
                : null);

    private static MetricComparison<long> EmptyLongMetric() => Compare(0, 0);
    private static MetricComparison<decimal> EmptyDecimalMetric() =>
        new(new MetricValue<decimal>(null, false), new MetricValue<decimal>(null, false), null, null);
    private static MetricComparison<long> SuppressedLongMetric() =>
        new(new MetricValue<long>(null, true), new MetricValue<long>(null, true), null, null);
    private static MetricComparison<decimal> SuppressedDecimalMetric() =>
        new(new MetricValue<decimal>(null, true), new MetricValue<decimal>(null, true), null, null);

    private static AttentionItem ToAttentionItem(AttentionProjection row) =>
        new(row.ReasonCode, row.Severity, row.TargetType, row.TargetId, row.Title, row.Action);
}
