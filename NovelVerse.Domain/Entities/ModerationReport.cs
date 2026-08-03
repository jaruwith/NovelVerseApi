using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Exceptions;

namespace NovelVerse.Domain.Entities;

public sealed class ModerationReport
{
    private ModerationReport() { Comment = string.Empty; }
    public ModerationReport(Guid id, Guid reporterUserId, ModerationTargetType targetType,
        Guid targetId, ModerationReason reason, string? comment, DateTimeOffset now)
    {
        Id = id; ReporterUserId = reporterUserId; TargetType = targetType; TargetId = targetId;
        Reason = reason; Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        Status = ModerationReportStatus.Open; CreatedAt = UpdatedAt = now;
    }
    public Guid Id { get; private set; }
    public Guid? ReporterUserId { get; private set; }
    public ModerationTargetType TargetType { get; private set; }
    public Guid TargetId { get; private set; }
    public ModerationReason Reason { get; private set; }
    public string? Comment { get; private set; }
    public ModerationReportStatus Status { get; private set; }
    public Guid? AssignedModeratorUserId { get; private set; }
    public string? ResolutionNote { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public int Version { get; private set; }
    public CommentReportEvidence? CommentEvidence { get; private set; }

    public void UnlinkReporter(DateTimeOffset now)
    {
        if (ReporterUserId is null) return;
        ReporterUserId = null;
        UpdatedAt = now;
        Version++;
    }

    public void StartReview(Guid moderatorId, DateTimeOffset now)
    {
        if (Status != ModerationReportStatus.Open) Conflict();
        Status = ModerationReportStatus.UnderReview; AssignedModeratorUserId = moderatorId;
        ReviewedAt = UpdatedAt = now; Version++;
    }
    public void Resolve(Guid moderatorId, ModerationReportStatus status, string? note, DateTimeOffset now)
    {
        if (Status is not (ModerationReportStatus.Open or ModerationReportStatus.UnderReview) ||
            status is not (ModerationReportStatus.ActionTaken or ModerationReportStatus.Dismissed)) Conflict();
        Status = status; AssignedModeratorUserId = moderatorId;
        ReviewedAt ??= now; ResolvedAt = UpdatedAt = now;
        ResolutionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(); Version++;
    }
    private static void Conflict() => throw new ModerationStateConflictException("The report workflow transition conflicts with its current state.");
}
