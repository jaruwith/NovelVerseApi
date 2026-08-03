using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Moderation.Responses;

public sealed record ModerationReportResponse(Guid Id, ModerationReportStatus Status, DateTimeOffset CreatedAt);
public sealed record ModerationReportDetailResponse(
    Guid Id, Guid? ReporterUserId, ModerationTargetType TargetType, Guid TargetId,
    ModerationReason Reason, string? Comment, ModerationReportStatus Status,
    Guid? AssignedModeratorUserId, string? ResolutionNote, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, DateTimeOffset? ReviewedAt, DateTimeOffset? ResolvedAt,
    CommentReportEvidenceResponse? CommentEvidence);
public sealed record CommentReportEvidenceResponse(
    Guid CommentId, string BodySnapshot, bool IsSpoiler,
    DateTimeOffset CommentCreatedAt, DateTimeOffset? CommentEditedAt,
    DateTimeOffset EvidenceCreatedAt, byte[] IntegrityHash,
    string CurrentState, int CurrentVersion);
public sealed record ModerationActionResponse(
    ModerationTargetType TargetType, Guid TargetId, ModerationVisibility State,
    DateTimeOffset ChangedAt, Guid OperationId);
