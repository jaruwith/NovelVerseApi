using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.ReaderNavigation;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class CreatorEpisodeNavigationReadStore(NovelVerseDbContext dbContext)
    : ICreatorEpisodeNavigationReadStore
{
    public async Task<CreatorEpisodeNavigationResponse?> GetAsync(
        string creatorSlug,
        string storySlug,
        string episodeSlug,
        CancellationToken cancellationToken)
    {
        var row = await dbContext.Database.SqlQuery<NavigationRow>($"""
            WITH current_episode AS MATERIALIZED
            (
                SELECT
                    story.id AS story_id,
                    story.title AS story_title,
                    profile.creator_slug AS creator_slug,
                    story.slug AS story_slug,
                    story.story_type AS story_type,
                    episode.id AS current_episode_id,
                    episode.title AS current_episode_title,
                    episode.slug AS current_episode_slug,
                    episode.episode_number AS current_episode_number,
                    episode.sort_order AS current_sort_order,
                    episode.visibility AS current_visibility
                FROM stories AS story
                INNER JOIN user_profiles AS profile
                    ON profile.user_id = story.creator_user_id
                INNER JOIN episodes AS episode
                    ON episode.story_id = story.id
                WHERE profile.creator_slug = {creatorSlug}
                    AND story.slug = {storySlug}
                    AND episode.slug = {episodeSlug}
                    AND story.status = 'Published'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                    AND episode.status = 'Published'
                    AND episode.deleted_at IS NULL
                    AND episode.moderation_visibility = 'Visible'
                    AND episode.visibility IN ('Public', 'Unlisted')
                LIMIT 1
            )
            SELECT
                current_episode.story_id AS "StoryId",
                current_episode.story_title AS "StoryTitle",
                current_episode.creator_slug AS "CreatorSlug",
                current_episode.story_slug AS "StorySlug",
                current_episode.story_type AS "StoryType",
                current_episode.current_episode_id AS "CurrentEpisodeId",
                current_episode.current_episode_title AS "CurrentEpisodeTitle",
                current_episode.current_episode_slug AS "CurrentEpisodeSlug",
                current_episode.current_episode_number AS "CurrentEpisodeNumber",
                current_episode.current_sort_order AS "CurrentSortOrder",
                current_episode.current_visibility AS "CurrentVisibility",
                previous_episode.title AS "PreviousTitle",
                previous_episode.slug AS "PreviousSlug",
                previous_episode.episode_number AS "PreviousEpisodeNumber",
                next_episode.title AS "NextTitle",
                next_episode.slug AS "NextSlug",
                next_episode.episode_number AS "NextEpisodeNumber"
            FROM current_episode
            LEFT JOIN LATERAL
            (
                SELECT candidate.title, candidate.slug, candidate.episode_number
                FROM episodes AS candidate
                WHERE current_episode.current_visibility = 'Public'
                    AND candidate.story_id = current_episode.story_id
                    AND candidate.status = 'Published'
                    AND candidate.deleted_at IS NULL
                    AND candidate.moderation_visibility = 'Visible'
                    AND candidate.visibility = 'Public'
                    AND (candidate.sort_order, candidate.episode_number, candidate.id)
                        < (current_episode.current_sort_order, current_episode.current_episode_number, current_episode.current_episode_id)
                ORDER BY candidate.sort_order DESC, candidate.episode_number DESC, candidate.id DESC
                LIMIT 1
            ) AS previous_episode ON TRUE
            LEFT JOIN LATERAL
            (
                SELECT candidate.title, candidate.slug, candidate.episode_number
                FROM episodes AS candidate
                WHERE current_episode.current_visibility = 'Public'
                    AND candidate.story_id = current_episode.story_id
                    AND candidate.status = 'Published'
                    AND candidate.deleted_at IS NULL
                    AND candidate.moderation_visibility = 'Visible'
                    AND candidate.visibility = 'Public'
                    AND (candidate.sort_order, candidate.episode_number, candidate.id)
                        > (current_episode.current_sort_order, current_episode.current_episode_number, current_episode.current_episode_id)
                ORDER BY candidate.sort_order, candidate.episode_number, candidate.id
                LIMIT 1
            ) AS next_episode ON TRUE
            """)
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        return new CreatorEpisodeNavigationResponse(
            new NavigationStorySummary(
                row.StoryId,
                row.StoryTitle,
                row.CreatorSlug,
                row.StorySlug,
                Enum.Parse<StoryType>(row.StoryType, ignoreCase: false)),
            new NavigationCurrentEpisodeSummary(
                row.CurrentEpisodeId,
                row.CurrentEpisodeTitle,
                row.CurrentEpisodeSlug,
                row.CurrentEpisodeNumber,
                row.CurrentSortOrder,
                Enum.Parse<EpisodeVisibility>(row.CurrentVisibility, ignoreCase: false)),
            Adjacent(row.PreviousTitle, row.PreviousSlug, row.PreviousEpisodeNumber),
            Adjacent(row.NextTitle, row.NextSlug, row.NextEpisodeNumber));
    }

    private static NavigationAdjacentEpisodeSummary? Adjacent(
        string? title,
        string? slug,
        int? episodeNumber)
        => title is null || slug is null || episodeNumber is null
            ? null
            : new NavigationAdjacentEpisodeSummary(title, slug, episodeNumber.Value);

    private sealed class NavigationRow
    {
        public Guid StoryId { get; set; }
        public required string StoryTitle { get; set; }
        public required string CreatorSlug { get; set; }
        public required string StorySlug { get; set; }
        public required string StoryType { get; set; }
        public Guid CurrentEpisodeId { get; set; }
        public required string CurrentEpisodeTitle { get; set; }
        public required string CurrentEpisodeSlug { get; set; }
        public int CurrentEpisodeNumber { get; set; }
        public int CurrentSortOrder { get; set; }
        public required string CurrentVisibility { get; set; }
        public string? PreviousTitle { get; set; }
        public string? PreviousSlug { get; set; }
        public int? PreviousEpisodeNumber { get; set; }
        public string? NextTitle { get; set; }
        public string? NextSlug { get; set; }
        public int? NextEpisodeNumber { get; set; }
    }
}
