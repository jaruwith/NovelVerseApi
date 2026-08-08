using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Linq.Expressions;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Moderation.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Notifications;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class ModerationRepository(
    NovelVerseDbContext db,
    NotificationProducerSupport notifications) : IModerationRepository
{
    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var result = await operation(ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await transaction.RollbackAsync(ct);
            throw new ConflictException("The operation conflicts with current moderation state.");
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            throw new ConflictException("The moderation target changed concurrently. Refresh and try again.");
        }
    }

    public async Task<bool> IsReportableAsync(
        Guid reporterId, ModerationTargetType type, Guid id, CancellationToken ct) => type switch
        {
            ModerationTargetType.Story => await PublicStories().AnyAsync(x => x.Id == id, ct),
            ModerationTargetType.Episode => await PublicEpisodes().AnyAsync(x => x.Id == id, ct),
            ModerationTargetType.User => await db.UserProfiles.AsNoTracking().AnyAsync(x =>
                x.UserId == id && x.CreatorSlug != null &&
                x.ModerationVisibility == ModerationVisibility.Visible, ct),
            ModerationTargetType.Comment => await FindReportableCommentAsync(id, ct) is not null,
            _ => false
        };

    public async Task RequireActiveActorAsync(Guid actorId, CancellationToken ct)
    {
        _ = await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"community-actor:{actorId:D}"}, 0))", ct);
        if (!await db.Users.AnyAsync(user => user.Id == actorId &&
                user.Status == UserStatus.Active && user.DeletedAt == null, ct))
            throw new UnauthorizedAccessException("The authenticated account is unavailable.");
    }

    public Task<Comment?> FindReportableCommentAsync(Guid commentId, CancellationToken ct) =>
        db.Comments.FromSqlInterpolated($"""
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
            """).SingleOrDefaultAsync(ct);

    public Task<bool> ActiveDuplicateExistsAsync(Guid reporterId, ModerationTargetType type, Guid id,
        ModerationReason reason, CancellationToken ct) =>
        db.ModerationReports.AnyAsync(x => x.ReporterUserId == reporterId && x.TargetType == type &&
            x.TargetId == id && x.Reason == reason &&
            (x.Status == ModerationReportStatus.Open || x.Status == ModerationReportStatus.UnderReview), ct);

    public void Add(ModerationReport report) => db.ModerationReports.Add(report);
    public void Add(ModerationAudit audit) => db.ModerationAudits.Add(audit);
    public void Add(CommentReportEvidence evidence) => db.CommentReportEvidence.Add(evidence);
    public Task<ModerationReport?> FindReportAsync(Guid id, CancellationToken ct) =>
        db.ModerationReports.SingleOrDefaultAsync(x => x.Id == id, ct);

    public async Task<(IReadOnlyCollection<ModerationReportDetailResponse> Items, long Total)> ListAsync(
        ModerationQueueRequest request, CancellationToken ct)
    {
        var query = db.ModerationReports.AsNoTracking();
        if (request.Status.HasValue) query = query.Where(x => x.Status == request.Status);
        if (request.TargetType.HasValue) query = query.Where(x => x.TargetType == request.TargetType);
        if (request.Reason.HasValue) query = query.Where(x => x.Reason == request.Reason);
        if (request.AssignedModeratorUserId.HasValue)
            query = query.Where(x => x.AssignedModeratorUserId == request.AssignedModeratorUserId);
        var total = await query.LongCountAsync(ct);
        query = request.Sort == "OLDEST"
            ? query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            : query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id);
        var items = await query.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize)
            .Select(Projection).ToListAsync(ct);
        return (items, total);
    }

    public Task<ModerationReportDetailResponse?> GetDetailAsync(Guid id, CancellationToken ct) =>
        db.ModerationReports.AsNoTracking().Where(x => x.Id == id).Select(Projection).SingleOrDefaultAsync(ct);
    public Task<Story?> FindStoryAsync(Guid id, CancellationToken ct) =>
        db.Stories.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<Episode?> FindEpisodeAsync(Guid id, CancellationToken ct) =>
        db.Episodes.Include(x => x.Story).SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<UserProfile?> FindProfileAsync(Guid userId, CancellationToken ct) =>
        db.UserProfiles.SingleOrDefaultAsync(x => x.UserId == userId, ct);
    public Task<Comment?> FindCommentAsync(Guid id, CancellationToken ct) =>
        db.Comments.Where(comment => comment.Id == id &&
            ((comment.Thread.Story != null && comment.Thread.Story.DeletedAt == null) ||
             (comment.Thread.Episode != null && comment.Thread.Episode.DeletedAt == null &&
              comment.Thread.Episode.Story.DeletedAt == null)))
            .SingleOrDefaultAsync(ct);
    public Task<ModerationAudit?> FindAuditByOperationAsync(Guid operationId, CancellationToken ct) =>
        db.ModerationAudits.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == operationId, ct);

    public Task<Guid?> FindReportRecipientCandidateAsync(Guid reportId, CancellationToken ct) =>
        db.ModerationReports.AsNoTracking()
            .Where(report => report.Id == reportId)
            .Select(report => report.ReporterUserId)
            .SingleOrDefaultAsync(ct);

    public Task<Guid?> FindTargetOwnerCandidateAsync(
        ModerationTargetType targetType,
        Guid targetId,
        CancellationToken ct) => targetType switch
        {
            ModerationTargetType.Story => db.Stories.AsNoTracking()
                .Where(story => story.Id == targetId)
                .Select(story => (Guid?)story.CreatorUserId)
                .SingleOrDefaultAsync(ct),
            ModerationTargetType.Episode => db.Episodes.AsNoTracking()
                .Where(episode => episode.Id == targetId)
                .Select(episode => (Guid?)episode.Story.CreatorUserId)
                .SingleOrDefaultAsync(ct),
            ModerationTargetType.Comment => db.Comments.AsNoTracking()
                .Where(comment => comment.Id == targetId)
                .Select(comment => comment.AuthorUserId)
                .SingleOrDefaultAsync(ct),
            ModerationTargetType.User => db.UserProfiles.AsNoTracking()
                .Where(profile => profile.UserId == targetId)
                .Select(profile => (Guid?)profile.UserId)
                .SingleOrDefaultAsync(ct),
            _ => Task.FromResult<Guid?>(null)
        };

    public Task LockNotificationUsersAsync(
        IEnumerable<Guid?> userIds,
        CancellationToken ct) => notifications.LockUsersAsync(userIds, ct);

    public Task<bool> IsNotificationRecipientEligibleAsync(Guid userId, CancellationToken ct) =>
        notifications.IsEligibleRecipientAsync(userId, ct);

    private IQueryable<Story> PublicStories() => db.Stories.AsNoTracking().Where(x =>
        x.Status == StoryStatus.Published && x.Visibility == StoryVisibility.Public &&
        x.DeletedAt == null && x.ModerationVisibility == ModerationVisibility.Visible &&
        x.Episodes.Any(e => e.Status == EpisodeStatus.Published &&
            e.Visibility == EpisodeVisibility.Public && e.DeletedAt == null &&
            e.ModerationVisibility == ModerationVisibility.Visible));

    private IQueryable<Episode> PublicEpisodes() => db.Episodes.AsNoTracking().Where(x =>
        x.Status == EpisodeStatus.Published && x.Visibility == EpisodeVisibility.Public &&
        x.DeletedAt == null && x.ModerationVisibility == ModerationVisibility.Visible &&
        x.Story.Status == StoryStatus.Published && x.Story.Visibility == StoryVisibility.Public &&
        x.Story.DeletedAt == null && x.Story.ModerationVisibility == ModerationVisibility.Visible);

    private static readonly Expression<Func<ModerationReport, ModerationReportDetailResponse>> Projection =
        x => new ModerationReportDetailResponse(
            x.Id, x.ReporterUserId, x.TargetType, x.TargetId, x.Reason, x.Comment, x.Status,
            x.AssignedModeratorUserId, x.ResolutionNote, x.CreatedAt, x.UpdatedAt, x.ReviewedAt, x.ResolvedAt,
            x.CommentEvidence == null ? null : new CommentReportEvidenceResponse(
                x.CommentEvidence.CommentId, x.CommentEvidence.BodySnapshot, x.CommentEvidence.IsSpoiler,
                x.CommentEvidence.CommentCreatedAt, x.CommentEvidence.CommentEditedAt,
                x.CommentEvidence.EvidenceCreatedAt, x.CommentEvidence.IntegrityHash,
                x.CommentEvidence.Comment.DeletionKind != CommentDeletionKind.None ? "DELETED" :
                    x.CommentEvidence.Comment.ModerationVisibility == ModerationVisibility.Hidden ? "HIDDEN" : "VISIBLE",
                x.CommentEvidence.Comment.Version));
}
