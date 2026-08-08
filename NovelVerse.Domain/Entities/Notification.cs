using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Rules;

namespace NovelVerse.Domain.Entities;

public sealed class Notification
{
    private Notification() => DeduplicationKey = [];

    public Notification(
        Guid id,
        Guid recipientUserId,
        NotificationEventType type,
        Guid? actorUserId,
        string? actorDisplaySnapshot,
        NotificationTargetType targetType,
        Guid targetId,
        string? targetTitleSnapshot,
        string? targetRouteSnapshot,
        NotificationOutcomeCode? outcomeCode,
        DateTimeOffset createdAt,
        Guid sourceEventId,
        byte[] deduplicationKey)
    {
        if (id == Guid.Empty || recipientUserId == Guid.Empty || targetId == Guid.Empty || sourceEventId == Guid.Empty)
            throw new ArgumentException("Notification identities must not be empty.");
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("Actor identity must be null or nonempty.", nameof(actorUserId));
        NotificationSafetyRules.RequireUtc(createdAt, nameof(createdAt));
        NotificationSafetyRules.RequireSha256(deduplicationKey, nameof(deduplicationKey));

        Id = id;
        RecipientUserId = recipientUserId;
        Type = type;
        ActorUserId = actorUserId;
        ActorDisplaySnapshot = NotificationSafetyRules.NormalizeOptionalPlainText(
            actorDisplaySnapshot, 100, nameof(actorDisplaySnapshot));
        TargetType = targetType;
        TargetId = targetId;
        TargetTitleSnapshot = NotificationSafetyRules.NormalizeOptionalPlainText(
            targetTitleSnapshot, 200, nameof(targetTitleSnapshot));
        TargetRouteSnapshot = targetRouteSnapshot;
        OutcomeCode = outcomeCode;
        CreatedAt = createdAt;
        SourceEventId = sourceEventId;
        DeduplicationKey = deduplicationKey.ToArray();
    }

    public Guid Id { get; private set; }
    public Guid RecipientUserId { get; private set; }
    public NotificationEventType Type { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public string? ActorDisplaySnapshot { get; private set; }
    public NotificationTargetType TargetType { get; private set; }
    public Guid TargetId { get; private set; }
    public string? TargetTitleSnapshot { get; private set; }
    public string? TargetRouteSnapshot { get; private set; }
    public NotificationOutcomeCode? OutcomeCode { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }
    public Guid SourceEventId { get; private set; }
    public byte[] DeduplicationKey { get; private set; }

    public void ScrubActor()
    {
        ActorUserId = null;
        ActorDisplaySnapshot = null;
        if (TargetType is NotificationTargetType.CreatorProfile or NotificationTargetType.UserProfile)
            TargetRouteSnapshot = null;
    }
}
