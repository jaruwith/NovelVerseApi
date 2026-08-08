using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Infrastructure.Notifications;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class CommunityInteractionService(
    NovelVerseDbContext db,
    TimeProvider clock,
    NotificationProducerSupport notifications,
    INotificationTelemetry telemetry)
    : ICommunityInteractionService
{
    public Task<CommentLikeResponse> LikeAsync(
        Guid actorUserId, Guid commentId, CancellationToken cancellationToken) =>
        ChangeAsync(actorUserId, commentId, true, cancellationToken);

    public Task<CommentLikeResponse> UnlikeAsync(
        Guid actorUserId, Guid commentId, CancellationToken cancellationToken) =>
        ChangeAsync(actorUserId, commentId, false, cancellationToken);

    private async Task<CommentLikeResponse> ChangeAsync(
        Guid actorUserId, Guid commentId, bool liked, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync($"community-actor:{actorUserId:D}", cancellationToken);
        var actor = await db.Users.AsNoTracking().Where(user => user.Id == actorUserId)
            .Select(user => new { user.Status, user.DeletedAt }).SingleOrDefaultAsync(cancellationToken);
        if (actor is null || actor.DeletedAt is not null || actor.Status == UserStatus.Deleted)
            throw new UnauthorizedAccessException("The authenticated account is unavailable.");
        if (actor.Status != UserStatus.Active)
            throw new ForbiddenException("An ACTIVE account with accepted legal terms is required.");
        if (!await db.UserProfiles.AnyAsync(profile => profile.UserId == actorUserId, cancellationToken))
            throw new ForbiddenException("A complete user profile is required.");

        var recipientCandidate = await notifications.ResolveCommentAuthorCandidateAsync(
            commentId, requireRoot: false, cancellationToken);
        await notifications.LockUsersAsync(
            [actorUserId, recipientCandidate], cancellationToken);
        await LockLikeInteractionAsync(actorUserId, commentId, cancellationToken);
        var target = await db.Comments.FromSqlInterpolated($"""
            SELECT comment.*
            FROM comments AS comment
            INNER JOIN community_threads AS thread ON thread.id = comment.thread_id
            LEFT JOIN stories AS story ON story.id = thread.story_id
            LEFT JOIN episodes AS episode ON episode.id = thread.episode_id
            LEFT JOIN stories AS episode_story ON episode_story.id = episode.story_id
            WHERE comment.id = {commentId}
              AND comment.deletion_kind = 'None'
              AND comment.moderation_visibility = 'Visible'
              AND ((story.id IS NOT NULL AND story.status = 'Published' AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL AND story.moderation_visibility = 'Visible')
                OR (episode.id IS NOT NULL AND episode.status = 'Published'
                    AND episode.visibility IN ('Public', 'Unlisted') AND episode.deleted_at IS NULL
                    AND episode.moderation_visibility = 'Visible'
                    AND episode_story.status = 'Published' AND episode_story.visibility = 'Public'
                    AND episode_story.deleted_at IS NULL AND episode_story.moderation_visibility = 'Visible'))
            FOR UPDATE OF comment
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Community content was not found.");
        if (target.AuthorUserId == actorUserId)
            throw new ValidationException("A Comment author cannot Like their own Comment.");
        if (target.AuthorUserId != recipientCandidate)
            throw new ConflictException("The Comment owner changed concurrently.");

        var relationship = await db.CommentLikes.SingleOrDefaultAsync(
            item => item.UserId == actorUserId && item.CommentId == commentId, cancellationToken);
        string? producerOutcome = null;
        if (liked && relationship is null)
        {
            var now = clock.GetUtcNow();
            relationship = new CommentLike(Guid.NewGuid(), actorUserId, commentId, now);
            db.CommentLikes.Add(relationship);
            if (recipientCandidate is { } recipientUserId &&
                await notifications.IsEligibleRecipientAsync(recipientUserId, cancellationToken))
            {
                var actorSnapshot = await notifications.GetActorSnapshotAsync(
                    actorUserId, cancellationToken);
                var context = await notifications.GetCommentContextAsync(
                    commentId, cancellationToken)
                    ?? throw new InvalidOperationException("Committed Like Notification context is unavailable.");
                var write = await notifications.AddAsync(
                    new CommentLikeNotificationEvent(
                        now,
                        actorUserId,
                        actorSnapshot.DisplayName,
                        recipientUserId,
                        relationship.Id,
                        commentId,
                        new CommentNotificationPayload(context.TargetTitle, context.Route(commentId))),
                    cancellationToken);
                producerOutcome = write.Inserted ? "written" : "duplicate_intent";
            }
            else producerOutcome = "recipient_ineligible";
            await db.SaveChangesAsync(cancellationToken);
        }
        else if (liked)
        {
            producerOutcome = "source_replay";
        }
        else if (!liked && relationship is not null)
        {
            db.CommentLikes.Remove(relationship);
            await db.SaveChangesAsync(cancellationToken);
        }

        var count = await db.CommentLikes.CountAsync(item => item.CommentId == commentId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (producerOutcome is not null)
            telemetry.RecordProducer(NotificationEventType.CommentLikeCreated, producerOutcome);
        return new CommentLikeResponse(commentId, count, liked, true);
    }

    private Task LockAsync(string key, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);

    private Task LockLikeInteractionAsync(
        Guid actorUserId,
        Guid commentId,
        CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            WITH comment_lock AS MATERIALIZED
            (
                SELECT pg_advisory_xact_lock(hashtextextended({$"community-comment:{commentId:D}"}, 0)) AS locked
            )
            SELECT pg_advisory_xact_lock(hashtextextended({$"comment-like:{actorUserId:D}:{commentId:D}"}, 0))
            FROM comment_lock
            """, cancellationToken);
}
