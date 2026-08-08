using System.Text;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Rules;

namespace NovelVerse.Domain.Entities;

public sealed class NotificationOutboxEvent
{
    public const int MaximumPayloadBytes = 4 * 1024;
    public const int MaximumAttempts = 8;

    private NotificationOutboxEvent()
    {
        DeduplicationKey = [];
        Payload = "{}";
    }

    public NotificationOutboxEvent(
        Guid id,
        NotificationEventType eventType,
        int schemaVersion,
        DateTimeOffset occurredAt,
        DateTimeOffset availableAt,
        Guid? actorUserId,
        string? actorDisplaySnapshot,
        Guid recipientUserId,
        NotificationTargetType targetType,
        Guid targetId,
        NotificationSourceAggregateType sourceAggregateType,
        Guid sourceAggregateId,
        int sourceAggregateVersion,
        byte[] deduplicationKey,
        string payload)
    {
        if (id == Guid.Empty || recipientUserId == Guid.Empty || targetId == Guid.Empty || sourceAggregateId == Guid.Empty)
            throw new ArgumentException("Notification event identities must not be empty.");
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("Actor identity must be null or nonempty.", nameof(actorUserId));
        if (schemaVersion < 1 || sourceAggregateVersion < 1)
            throw new ArgumentOutOfRangeException(nameof(schemaVersion));
        NotificationSafetyRules.RequireUtc(occurredAt, nameof(occurredAt));
        NotificationSafetyRules.RequireUtc(availableAt, nameof(availableAt));
        if (availableAt < occurredAt)
            throw new ArgumentException("Availability cannot precede occurrence.", nameof(availableAt));
        NotificationSafetyRules.RequireSha256(deduplicationKey, nameof(deduplicationKey));
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        if (Encoding.UTF8.GetByteCount(payload) > MaximumPayloadBytes)
            throw new ArgumentException("Notification payload exceeds 4 KiB.", nameof(payload));

        Id = id;
        EventType = eventType;
        SchemaVersion = schemaVersion;
        OccurredAt = occurredAt;
        AvailableAt = availableAt;
        ActorUserId = actorUserId;
        ActorDisplaySnapshot = NotificationSafetyRules.NormalizeOptionalPlainText(
            actorDisplaySnapshot, 100, nameof(actorDisplaySnapshot));
        RecipientUserId = recipientUserId;
        TargetType = targetType;
        TargetId = targetId;
        SourceAggregateType = sourceAggregateType;
        SourceAggregateId = sourceAggregateId;
        SourceAggregateVersion = sourceAggregateVersion;
        DeduplicationKey = deduplicationKey.ToArray();
        Payload = payload;
    }

    public Guid Id { get; private set; }
    public NotificationEventType EventType { get; private set; }
    public int SchemaVersion { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset AvailableAt { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public string? ActorDisplaySnapshot { get; private set; }
    public Guid RecipientUserId { get; private set; }
    public NotificationTargetType TargetType { get; private set; }
    public Guid TargetId { get; private set; }
    public NotificationSourceAggregateType SourceAggregateType { get; private set; }
    public Guid SourceAggregateId { get; private set; }
    public int SourceAggregateVersion { get; private set; }
    public byte[] DeduplicationKey { get; private set; }
    public string Payload { get; private set; }
    public int AttemptCount { get; private set; }
    public Guid? LockedBy { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    public DateTimeOffset? DeadLetteredAt { get; private set; }
    public NotificationProcessingOutcome? ProcessingOutcome { get; private set; }
    public string? LastErrorCode { get; private set; }
    public DateTimeOffset? LastErrorAt { get; private set; }

    public bool IsTerminal => ProcessedAt is not null || DeadLetteredAt is not null;

    public void ScrubActor()
    {
        ActorUserId = null;
        ActorDisplaySnapshot = null;
    }
}
