using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.CreatorDashboard;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class CreatorDashboardReadStore(NovelVerseDbContext db) : ICreatorDashboardReadStore
{
    public Task<CreatorIdentityProjection?> GetIdentityAsync(Guid currentUserId, CancellationToken ct) =>
        db.Users
            .AsNoTracking()
            .Where(user => user.Id == currentUserId)
            .Select(user => new CreatorIdentityProjection(
                user.Status,
                db.UserProfiles
                    .Where(profile => profile.UserId == user.Id)
                    .Select(profile => (Guid?)profile.Id)
                    .SingleOrDefault(),
                db.UserProfiles
                    .Where(profile => profile.UserId == user.Id)
                    .Select(profile => profile.DisplayName)
                    .SingleOrDefault() ?? string.Empty,
                db.UserProfiles
                    .Where(profile => profile.UserId == user.Id)
                    .Select(profile => profile.CreatorSlug)
                    .SingleOrDefault(),
                db.UserProfiles
                    .Where(profile => profile.UserId == user.Id)
                    .Select(profile => (ModerationVisibility?)profile.ModerationVisibility)
                    .SingleOrDefault() ?? ModerationVisibility.Visible,
                db.UserProfiles
                    .Where(profile => profile.UserId == user.Id)
                    .Select(profile => (DateTimeOffset?)profile.UpdatedAt)
                    .SingleOrDefault() ?? user.UpdatedAt,
                db.CreatorFollows.LongCount(follow =>
                    db.UserProfiles.Any(profile =>
                        profile.UserId == user.Id &&
                        profile.Id == follow.CreatorProfileId)),
                db.StoryBookmarks.LongCount(bookmark =>
                    db.Stories.Any(story =>
                        story.Id == bookmark.StoryId &&
                        story.CreatorUserId == user.Id &&
                        story.Status != StoryStatus.Deleted)),
                db.StoryLikes.LongCount(like =>
                    db.Stories.Any(story =>
                        story.Id == like.StoryId &&
                        story.CreatorUserId == user.Id &&
                        story.Status != StoryStatus.Deleted))))
            .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<StoryCountProjection>> GetStoryCountsAsync(
        Guid currentUserId,
        CancellationToken ct) =>
        await db.Stories
            .AsNoTracking()
            .Where(story =>
                story.CreatorUserId == currentUserId &&
                story.Status != StoryStatus.Deleted)
            .GroupBy(story => new
            {
                story.StoryType,
                story.Status,
                story.ModerationVisibility
            })
            .Select(group => new StoryCountProjection(
                group.Key.StoryType,
                group.Key.Status,
                group.Key.ModerationVisibility,
                group.LongCount()))
            .ToArrayAsync(ct);

    public async Task<IReadOnlyList<EpisodeCountProjection>> GetEpisodeCountsAsync(
        Guid currentUserId,
        CancellationToken ct) =>
        await (
            from episode in db.Episodes.AsNoTracking()
            join story in db.Stories.AsNoTracking() on episode.StoryId equals story.Id
            where story.CreatorUserId == currentUserId &&
                  story.Status != StoryStatus.Deleted &&
                  episode.Status != EpisodeStatus.Deleted
            group episode by new { episode.Status, episode.ModerationVisibility }
            into grouped
            select new EpisodeCountProjection(
                grouped.Key.Status,
                grouped.Key.ModerationVisibility,
                grouped.LongCount()))
            .ToArrayAsync(ct);

    public async Task<IReadOnlyList<RecentStoryItem>> GetRecentStoriesAsync(
        Guid currentUserId,
        bool draftsOnly,
        int limit,
        CancellationToken ct)
    {
        var stories = db.Stories
            .AsNoTracking()
            .Where(story =>
                story.CreatorUserId == currentUserId &&
                story.Status != StoryStatus.Deleted);
        if (draftsOnly)
            stories = stories.Where(story => story.Status == StoryStatus.Draft);

        return await stories
            .OrderByDescending(story => story.UpdatedAt)
            .ThenBy(story => story.Id)
            .Take(limit)
            .Select(story => new RecentStoryItem(
                story.Id,
                story.Title,
                story.Slug,
                story.StoryType,
                story.Status,
                story.Visibility,
                story.ModerationVisibility,
                story.UpdatedAt,
                story.PublishedAt,
                db.Episodes.LongCount(episode =>
                    episode.StoryId == story.Id &&
                    episode.Status == EpisodeStatus.Published),
                CanEdit: true,
                CanAddEpisode: true,
                CanViewPublic:
                    story.Status == StoryStatus.Published &&
                    story.Visibility == StoryVisibility.Public &&
                    story.ModerationVisibility == ModerationVisibility.Visible &&
                    db.UserProfiles.Any(profile =>
                        profile.UserId == currentUserId &&
                        profile.CreatorSlug != null &&
                        profile.ModerationVisibility == ModerationVisibility.Visible) &&
                    db.Episodes.Any(episode =>
                        episode.StoryId == story.Id &&
                        episode.Status == EpisodeStatus.Published &&
                        episode.Visibility == EpisodeVisibility.Public &&
                        episode.ModerationVisibility == ModerationVisibility.Visible)))
            .ToArrayAsync(ct);
    }

    public async Task<IReadOnlyList<RecentEpisodeItem>> GetRecentEpisodesAsync(
        Guid currentUserId,
        int limit,
        CancellationToken ct) =>
        await (
            from episode in db.Episodes.AsNoTracking()
            join story in db.Stories.AsNoTracking() on episode.StoryId equals story.Id
            where story.CreatorUserId == currentUserId &&
                  story.Status != StoryStatus.Deleted &&
                  episode.Status != EpisodeStatus.Deleted
            orderby episode.UpdatedAt descending, episode.Id
            select new RecentEpisodeItem(
                episode.Id,
                story.Id,
                story.Title,
                episode.Title,
                episode.Slug,
                episode.EpisodeNumber,
                story.StoryType,
                episode.Status,
                episode.Visibility,
                episode.ModerationVisibility,
                (story.StoryType == StoryType.Novel &&
                 db.EpisodeContentBlocks.Any(block =>
                     block.EpisodeId == episode.Id &&
                     block.BlockType == EpisodeContentBlockType.Text)) ||
                (story.StoryType == StoryType.Comic &&
                 db.ComicPages.Any(page => page.EpisodeId == episode.Id)) ||
                (story.StoryType == StoryType.Video &&
                 db.VideoContents.Any(video => video.EpisodeId == episode.Id))
                    ? ContentReadiness.Ready
                    : ContentReadiness.MissingRequiredContent,
                episode.UpdatedAt,
                episode.PublishedAt,
                CanEdit: true,
                CanViewPublic:
                    story.Status == StoryStatus.Published &&
                    story.Visibility == StoryVisibility.Public &&
                    story.ModerationVisibility == ModerationVisibility.Visible &&
                    episode.Status == EpisodeStatus.Published &&
                    episode.Visibility == EpisodeVisibility.Public &&
                    episode.ModerationVisibility == ModerationVisibility.Visible &&
                    db.UserProfiles.Any(profile =>
                        profile.UserId == currentUserId &&
                        profile.CreatorSlug != null &&
                        profile.ModerationVisibility == ModerationVisibility.Visible)))
            .Take(limit)
            .ToArrayAsync(ct);

    public async Task<IReadOnlyList<AttentionProjection>> GetAttentionAsync(
        Guid currentUserId,
        int limit,
        CancellationToken ct)
    {
        var ownedStories = db.Stories
            .AsNoTracking()
            .Where(story =>
                story.CreatorUserId == currentUserId &&
                story.Status != StoryStatus.Deleted);
        var ownedEpisodes =
            from episode in db.Episodes.AsNoTracking()
            join story in ownedStories on episode.StoryId equals story.Id
            where episode.Status != EpisodeStatus.Deleted
            select new { Episode = episode, Story = story };

        var hiddenStories = ownedStories
            .Where(story => story.ModerationVisibility == ModerationVisibility.Hidden)
            .Select(story => new
            {
                ReasonCode = AttentionReasonCode.StoryHidden,
                Severity = AttentionSeverity.Critical,
                TargetType = AttentionTargetType.Story,
                TargetId = story.Id,
                story.Title,
                Action = AttentionAction.ManageStory,
                story.UpdatedAt
            });

        var hiddenEpisodes = ownedEpisodes
            .Where(row => row.Episode.ModerationVisibility == ModerationVisibility.Hidden)
            .Select(row => new
            {
                ReasonCode = AttentionReasonCode.EpisodeHidden,
                Severity = AttentionSeverity.Critical,
                TargetType = AttentionTargetType.Episode,
                TargetId = row.Episode.Id,
                row.Episode.Title,
                Action = AttentionAction.EditEpisode,
                row.Episode.UpdatedAt
            });

        var publishedWithoutPublicEpisode = ownedStories
            .Where(story =>
                story.Status == StoryStatus.Published &&
                !db.Episodes.Any(episode =>
                    episode.StoryId == story.Id &&
                    episode.Status == EpisodeStatus.Published &&
                    episode.Visibility == EpisodeVisibility.Public &&
                    episode.ModerationVisibility == ModerationVisibility.Visible))
            .Select(story => new
            {
                ReasonCode = AttentionReasonCode.PublishedStoryNoPublicEpisode,
                Severity = AttentionSeverity.Warning,
                TargetType = AttentionTargetType.Story,
                TargetId = story.Id,
                story.Title,
                Action = AttentionAction.AddEpisode,
                story.UpdatedAt
            });

        var draftWithoutEpisode = ownedStories
            .Where(story =>
                story.Status == StoryStatus.Draft &&
                !db.Episodes.Any(episode =>
                    episode.StoryId == story.Id &&
                    episode.Status != EpisodeStatus.Deleted))
            .Select(story => new
            {
                ReasonCode = AttentionReasonCode.DraftStoryNoEpisode,
                Severity = AttentionSeverity.Info,
                TargetType = AttentionTargetType.Story,
                TargetId = story.Id,
                story.Title,
                Action = AttentionAction.AddEpisode,
                story.UpdatedAt
            });

        var draftMissingContent = ownedEpisodes
            .Where(row =>
                row.Episode.Status == EpisodeStatus.Draft &&
                !(
                    (row.Story.StoryType == StoryType.Novel &&
                     db.EpisodeContentBlocks.Any(block =>
                         block.EpisodeId == row.Episode.Id &&
                         block.BlockType == EpisodeContentBlockType.Text)) ||
                    (row.Story.StoryType == StoryType.Comic &&
                     db.ComicPages.Any(page => page.EpisodeId == row.Episode.Id)) ||
                    (row.Story.StoryType == StoryType.Video &&
                     db.VideoContents.Any(video => video.EpisodeId == row.Episode.Id))))
            .Select(row => new
            {
                ReasonCode = AttentionReasonCode.DraftEpisodeMissingContent,
                Severity = AttentionSeverity.Warning,
                TargetType = AttentionTargetType.Episode,
                TargetId = row.Episode.Id,
                row.Episode.Title,
                Action = AttentionAction.EditEpisode,
                row.Episode.UpdatedAt
            });

        return await hiddenStories
            .Concat(hiddenEpisodes)
            .Concat(publishedWithoutPublicEpisode)
            .Concat(draftWithoutEpisode)
            .Concat(draftMissingContent)
            .OrderByDescending(item => item.Severity)
            .ThenByDescending(item => item.UpdatedAt)
            .ThenBy(item => item.TargetId)
            .Take(limit)
            .Select(item => new AttentionProjection(
                item.ReasonCode,
                item.Severity,
                item.TargetType,
                item.TargetId,
                item.Title,
                item.Action,
                item.UpdatedAt))
            .ToArrayAsync(ct);
    }

    public Task<PerformanceSessionProjection> GetPerformanceSessionsAsync(
        Guid currentUserId,
        DateTimeOffset previousStart,
        DateTimeOffset currentStart,
        DateTimeOffset currentEnd,
        CancellationToken ct) =>
        GetPerformanceSessionsCore(
            currentUserId,
            previousStart,
            currentStart,
            currentEnd,
            ct);

    private async Task<PerformanceSessionProjection> GetPerformanceSessionsCore(
        Guid currentUserId,
        DateTimeOffset previousStart,
        DateTimeOffset currentStart,
        DateTimeOffset currentEnd,
        CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<PerformanceSessionSqlRow>(
            $"""
             WITH eligible AS MATERIALIZED
             (
                 SELECT session.viewer_kind,
                        session.user_id,
                        session.anonymous_viewer_digest,
                        session.qualified_at,
                        session.completed_at,
                        session.qualified_at >= {currentStart} AS is_current
                 FROM engagement_sessions AS session
                 INNER JOIN stories AS story
                     ON story.id = session.story_id
                 INNER JOIN episodes AS episode
                     ON episode.id = session.episode_id
                    AND episode.story_id = session.story_id
                 WHERE story.creator_user_id = {currentUserId}
                   AND story.status <> 'Deleted'
                   AND episode.status <> 'Deleted'
                   AND session.episode_id IS NOT NULL
                   AND session.qualified_at >= {previousStart}
                   AND session.qualified_at < {currentEnd}
                   AND (session.user_id IS NULL OR session.user_id <> {currentUserId})
             ),
             totals AS
             (
                 SELECT count(*) FILTER (WHERE qualified_at >= {currentStart})::bigint
                        AS "CurrentQualifiedViews",
                        count(*) FILTER (WHERE qualified_at < {currentStart})::bigint
                        AS "PreviousQualifiedViews",
                        count(*) FILTER (
                            WHERE qualified_at >= {currentStart}
                              AND completed_at IS NOT NULL
                              AND completed_at < {currentEnd})::bigint
                        AS "CurrentCompletedSessions",
                        count(*) FILTER (
                            WHERE qualified_at < {currentStart}
                              AND completed_at IS NOT NULL
                              AND completed_at < {currentStart})::bigint
                        AS "PreviousCompletedSessions"
                 FROM eligible
             ),
             unique_counts AS MATERIALIZED
             (
                 SELECT identity.is_current,
                        count(*)::bigint AS unique_viewers
                 FROM
                 (
                     SELECT eligible.is_current,
                            eligible.viewer_kind,
                            eligible.user_id,
                            eligible.anonymous_viewer_digest
                     FROM eligible
                     GROUP BY eligible.is_current, eligible.viewer_kind,
                              eligible.user_id,
                              eligible.anonymous_viewer_digest
                 ) AS identity
                 GROUP BY identity.is_current
             )
             SELECT totals."CurrentQualifiedViews",
                    totals."PreviousQualifiedViews",
                    coalesce((
                        SELECT unique_viewers
                        FROM unique_counts
                        WHERE is_current), 0)::bigint AS "CurrentUniqueViewers",
                    coalesce((
                        SELECT unique_viewers
                        FROM unique_counts
                        WHERE NOT is_current), 0)::bigint AS "PreviousUniqueViewers",
                    totals."CurrentCompletedSessions",
                    totals."PreviousCompletedSessions"
             FROM totals
             """)
            .SingleAsync(ct);
        return new PerformanceSessionProjection(
            row.CurrentQualifiedViews,
            row.PreviousQualifiedViews,
            row.CurrentUniqueViewers,
            0,
            row.PreviousUniqueViewers,
            0,
            row.CurrentCompletedSessions,
            row.PreviousCompletedSessions);
    }

    public Task<PerformanceActiveSecondsProjection> GetPerformanceActiveSecondsAsync(
        Guid currentUserId,
        DateTimeOffset previousStart,
        DateTimeOffset currentStart,
        DateTimeOffset currentEnd,
        CancellationToken ct) =>
        GetPerformanceActiveSecondsCore(
            currentUserId,
            previousStart,
            currentStart,
            currentEnd,
            ct);

    private async Task<PerformanceActiveSecondsProjection> GetPerformanceActiveSecondsCore(
        Guid currentUserId,
        DateTimeOffset previousStart,
        DateTimeOffset currentStart,
        DateTimeOffset currentEnd,
        CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<PerformanceActiveSecondsSqlRow>(
            $"""
             WITH eligible_sessions AS MATERIALIZED
             (
                 SELECT session.id,
                        session.qualified_at,
                        session.started_at,
                        session.last_activity_at,
                        session.accepted_active_seconds
                 FROM engagement_sessions AS session
                 INNER JOIN stories AS story
                     ON story.id = session.story_id
                 INNER JOIN episodes AS episode
                     ON episode.id = session.episode_id
                    AND episode.story_id = session.story_id
                 WHERE story.creator_user_id = {currentUserId}
                   AND story.status <> 'Deleted'
                   AND episode.status <> 'Deleted'
                   AND session.episode_id IS NOT NULL
                   AND session.qualified_at >= {previousStart}
                   AND session.qualified_at < {currentEnd}
                   AND (session.user_id IS NULL OR session.user_id <> {currentUserId})
             ),
             boundary_sessions AS MATERIALIZED
             (
                 SELECT session.id,
                        session.qualified_at
                 FROM eligible_sessions AS session
                 WHERE (session.qualified_at >= {currentStart}
                           AND (session.started_at < {currentStart}
                                OR session.last_activity_at >= {currentEnd}))
                    OR (session.qualified_at < {currentStart}
                           AND (session.started_at < {previousStart}
                                OR session.last_activity_at >= {currentStart}))
             ),
             corrections AS
             (
                 SELECT coalesce(sum(fact.accepted_active_seconds::bigint) FILTER (
                            WHERE session.qualified_at >= {currentStart}
                              AND (fact.server_accepted_at < {currentStart}
                                   OR fact.server_accepted_at >= {currentEnd})), 0)::bigint
                            AS current_outside,
                        coalesce(sum(fact.accepted_active_seconds::bigint) FILTER (
                            WHERE session.qualified_at < {currentStart}
                              AND (fact.server_accepted_at < {previousStart}
                                   OR fact.server_accepted_at >= {currentStart})), 0)::bigint
                            AS previous_outside
                 FROM boundary_sessions AS session
                 INNER JOIN engagement_activity_facts AS fact
                     ON fact.session_id = session.id
             )
             SELECT (coalesce(sum(session.accepted_active_seconds::bigint) FILTER (
                         WHERE session.qualified_at >= {currentStart}), 0)
                         - (SELECT current_outside FROM corrections))::bigint
                        AS "Current",
                    (coalesce(sum(session.accepted_active_seconds::bigint) FILTER (
                         WHERE session.qualified_at < {currentStart}), 0)
                         - (SELECT previous_outside FROM corrections))::bigint
                        AS "Previous"
             FROM eligible_sessions AS session
             """)
            .SingleAsync(ct);
        return new PerformanceActiveSecondsProjection(row.Current, row.Previous);
    }

    private sealed class PerformanceSessionSqlRow
    {
        public long CurrentQualifiedViews { get; init; }
        public long PreviousQualifiedViews { get; init; }
        public long CurrentUniqueViewers { get; init; }
        public long PreviousUniqueViewers { get; init; }
        public long CurrentCompletedSessions { get; init; }
        public long PreviousCompletedSessions { get; init; }
    }

    private sealed class PerformanceActiveSecondsSqlRow
    {
        public long Current { get; init; }
        public long Previous { get; init; }
    }
}
