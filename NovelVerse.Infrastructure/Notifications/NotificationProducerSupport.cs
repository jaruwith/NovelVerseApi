using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Notifications;

public sealed record NotificationActorSnapshot(string? DisplayName);

public sealed record NotificationCommentContext(
    Guid CommentId,
    Guid? ParentCommentId,
    Guid? AuthorUserId,
    string? TargetTitle,
    string CreatorSlug,
    string StorySlug,
    string? EpisodeSlug,
    string StoryType)
{
    public NotificationRouteDescriptor Route(Guid commentId) => new(
        EpisodeSlug is null
            ? NotificationRouteFamily.Story
            : StoryType switch
            {
                "Novel" => NotificationRouteFamily.Novel,
                "Comic" => NotificationRouteFamily.Comic,
                "Video" => NotificationRouteFamily.Video,
                _ => throw new InvalidOperationException("Unsupported Story type for Notification route.")
            },
        CreatorSlug,
        StorySlug,
        EpisodeSlug,
        commentId);
}

public sealed class NotificationProducerSupport(
    NovelVerseDbContext db,
    INotificationOutboxWriter writer)
{
    public async Task LockUsersAsync(
        IEnumerable<Guid?> userIds,
        CancellationToken cancellationToken)
    {
        foreach (var userId in userIds
                     .Where(value => value.HasValue && value.Value != Guid.Empty)
                     .Select(value => value!.Value)
                     .Distinct()
                     .Order())
        {
            _ = await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({$"notifications-user:{userId:D}"}, 0))",
                cancellationToken);
        }
    }

    public Task<bool> IsEligibleRecipientAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().AnyAsync(
            user => user.Id == userId &&
                    user.Status == UserStatus.Active &&
                    user.DeletedAt == null,
            cancellationToken);

    public async Task<NotificationActorSnapshot> GetActorSnapshotAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var row = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserId == userId)
            .Select(profile => new
            {
                profile.DisplayName,
                profile.ModerationVisibility
            })
            .SingleOrDefaultAsync(cancellationToken);
        return new NotificationActorSnapshot(
            row?.ModerationVisibility == ModerationVisibility.Visible
                ? row.DisplayName
                : null);
    }

    public Task<Guid?> ResolveCommentAuthorCandidateAsync(
        Guid commentId,
        bool requireRoot,
        CancellationToken cancellationToken) =>
        db.Comments.AsNoTracking()
            .Where(comment => comment.Id == commentId &&
                              (!requireRoot || comment.ParentCommentId == null))
            .Select(comment => comment.AuthorUserId)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<NotificationCommentContext?> GetCommentContextAsync(
        Guid commentId,
        CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQuery<NotificationCommentContext>($"""
            SELECT
                comment.id AS "CommentId",
                comment.parent_comment_id AS "ParentCommentId",
                comment.author_user_id AS "AuthorUserId",
                COALESCE(episode.title, story.title) AS "TargetTitle",
                creator_profile.creator_slug AS "CreatorSlug",
                story.slug AS "StorySlug",
                episode.slug AS "EpisodeSlug",
                story.story_type AS "StoryType"
            FROM comments AS comment
            INNER JOIN community_threads AS thread ON thread.id = comment.thread_id
            LEFT JOIN episodes AS episode ON episode.id = thread.episode_id
            INNER JOIN stories AS story ON story.id = COALESCE(thread.story_id, episode.story_id)
            INNER JOIN user_profiles AS creator_profile ON creator_profile.user_id = story.creator_user_id
            WHERE comment.id = {commentId}
              AND comment.deletion_kind = 'None'
              AND comment.moderation_visibility = 'Visible'
              AND story.status = 'Published'
              AND story.visibility = 'Public'
              AND story.deleted_at IS NULL
              AND story.moderation_visibility = 'Visible'
              AND (episode.id IS NULL OR
                   (episode.status = 'Published'
                    AND episode.visibility IN ('Public', 'Unlisted')
                    AND episode.deleted_at IS NULL
                    AND episode.moderation_visibility = 'Visible'))
            LIMIT 1
            """).ToArrayAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public Task<NotificationOutboxWriteResult> AddAsync(
        INotificationProducerEvent producerEvent,
        CancellationToken cancellationToken) =>
        writer.AddAsync(producerEvent.ToIntent(), cancellationToken);
}
