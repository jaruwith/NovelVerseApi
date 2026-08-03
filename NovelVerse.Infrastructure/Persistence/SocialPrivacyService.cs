using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class SocialPrivacyService(NovelVerseDbContext db) : ISocialPrivacyService
{
    public async Task<SocialPrivacyResult> UnlinkUserAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is not null)
            return await UnlinkWithinTransactionAsync(userId, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await UnlinkWithinTransactionAsync(userId, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<SocialPrivacyResult> UnlinkWithinTransactionAsync(
        Guid userId,
        CancellationToken ct)
    {
        await LockAsync($"social-actor:{userId}", ct);
        await LockAsync($"community-actor:{userId:D}", ct);

        var ownedProfileIds = await db.UserProfiles
            .Where(profile => profile.UserId == userId)
            .OrderBy(profile => profile.Id)
            .Select(profile => profile.Id)
            .ToArrayAsync(ct);

        foreach (var profileId in ownedProfileIds)
            await LockAsync($"social-profile:{profileId}", ct);

        var incomingFollows = ownedProfileIds.Length == 0
            ? 0
            : await db.CreatorFollows
                .Where(follow => ownedProfileIds.Contains(follow.CreatorProfileId))
                .ExecuteDeleteAsync(ct);
        var outgoingFollows = await db.CreatorFollows
            .Where(follow => follow.FollowerUserId == userId)
            .ExecuteDeleteAsync(ct);
        var storyLikes = await db.StoryLikes
            .Where(like => like.UserId == userId)
            .ExecuteDeleteAsync(ct);

        _ = await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT id
            FROM comments
            WHERE author_user_id = {userId}
            ORDER BY id
            FOR UPDATE
            """, ct);
        var outgoingCommentLikes = await db.CommentLikes
            .Where(like => like.UserId == userId)
            .ExecuteDeleteAsync(ct);
        var incomingCommentLikes = await db.CommentLikes
            .Where(like => db.Comments.Any(comment =>
                comment.Id == like.CommentId && comment.AuthorUserId == userId))
            .ExecuteDeleteAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var commentsUnlinked = await db.Comments
            .Where(comment => comment.AuthorUserId == userId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(comment => comment.Body, (string?)null)
                .SetProperty(comment => comment.IsSpoiler, false)
                .SetProperty(comment => comment.AuthorUserId, (Guid?)null)
                .SetProperty(comment => comment.DeletionKind, CommentDeletionKind.Account)
                .SetProperty(comment => comment.DeletedAt, comment => comment.DeletedAt ?? now)
                .SetProperty(comment => comment.UpdatedAt, now)
                .SetProperty(comment => comment.Version, comment => comment.Version + 1), ct);
        var reportsUnlinked = await db.ModerationReports
            .Where(report => report.ReporterUserId == userId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(report => report.ReporterUserId, (Guid?)null)
                .SetProperty(report => report.UpdatedAt, now)
                .SetProperty(report => report.Version, report => report.Version + 1), ct);

        return new SocialPrivacyResult(storyLikes, outgoingFollows, incomingFollows,
            outgoingCommentLikes, incomingCommentLikes, commentsUnlinked, reportsUnlinked);
    }

    private Task LockAsync(string key, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
            ct);
}
