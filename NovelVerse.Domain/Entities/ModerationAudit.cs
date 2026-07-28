using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class ModerationAudit
{
    private ModerationAudit() { PreviousState = NewState = string.Empty; }
    public ModerationAudit(Guid id, Guid moderatorUserId, ModerationAuditAction action,
        ModerationTargetType targetType, Guid targetId, Guid? reportId, ModerationReason? reasonCode,
        string? note, string previousState, string newState, DateTimeOffset createdAt, Guid operationId)
    {
        Id = id; ModeratorUserId = moderatorUserId; Action = action; TargetType = targetType;
        TargetId = targetId; ReportId = reportId; ReasonCode = reasonCode;
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        PreviousState = previousState; NewState = newState; CreatedAt = createdAt; OperationId = operationId;
    }
    public Guid Id { get; private set; }
    public Guid ModeratorUserId { get; private set; }
    public ModerationAuditAction Action { get; private set; }
    public ModerationTargetType TargetType { get; private set; }
    public Guid TargetId { get; private set; }
    public Guid? ReportId { get; private set; }
    public ModerationReason? ReasonCode { get; private set; }
    public string? Note { get; private set; }
    public string PreviousState { get; private set; }
    public string NewState { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid OperationId { get; private set; }
}
