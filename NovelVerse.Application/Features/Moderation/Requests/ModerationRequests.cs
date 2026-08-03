using System.ComponentModel.DataAnnotations;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Moderation.Requests;

public sealed record CreateModerationReportRequest(
    ModerationTargetType TargetType,
    Guid TargetId,
    ModerationReason? Reason,
    [param: MaxLength(1000)] string? Comment);
public sealed record CreateCommentReportRequest(
    ModerationReason? Reason,
    [param: MaxLength(1000)] string? Comment);
public sealed record ModerationQueueRequest(
    ModerationReportStatus? Status, ModerationTargetType? TargetType, ModerationReason? Reason,
    Guid? AssignedModeratorUserId, string Sort = "NEWEST", int Page = 1, int PageSize = 20);
public sealed record ModerationWorkflowRequest(
    ModerationReportStatus Status, [param: MaxLength(1000)] string? Note);
public sealed record ModerationActionRequest(
    ModerationTargetType TargetType, Guid TargetId, Guid? ReportId,
    ModerationReason? ReasonCode, [param: MaxLength(1000)] string? Note,
    Guid? OperationId = null);
