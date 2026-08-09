using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Notifications;

public enum NotificationFeedFilter
{
    All,
    Unread
}

public enum NotificationRouteFamily
{
    Story,
    Novel,
    Comic,
    Video
}

public sealed record NotificationRouteDescriptor(
    NotificationRouteFamily Family,
    string CreatorSlug,
    string StorySlug,
    string? EpisodeSlug = null,
    Guid? CommentId = null);

public interface INotificationEventPayload;

public sealed record CommentNotificationPayload(
    string? TargetTitle,
    NotificationRouteDescriptor? Route) : INotificationEventPayload;

public sealed record FollowNotificationPayload() : INotificationEventPayload;

public sealed record ModerationNotificationPayload(
    NotificationOutcomeCode Outcome,
    string? TargetTitle,
    NotificationRouteDescriptor? Route) : INotificationEventPayload;

public sealed record NotificationEventIntent(
    NotificationEventType EventType,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    Guid? ActorUserId,
    string? ActorDisplaySnapshot,
    Guid RecipientUserId,
    NotificationTargetType TargetType,
    Guid TargetId,
    NotificationSourceAggregateType SourceAggregateType,
    Guid SourceAggregateId,
    int SourceAggregateVersion,
    INotificationEventPayload Payload);

public interface INotificationProducerEvent
{
    NotificationEventIntent ToIntent();
}

public sealed record ReplyCreatedNotificationEvent(
    DateTimeOffset OccurredAt,
    Guid ActorUserId,
    string? ActorDisplaySnapshot,
    Guid RecipientUserId,
    Guid ReplyCommentId,
    CommentNotificationPayload Payload) : INotificationProducerEvent
{
    public NotificationEventIntent ToIntent() => new(
        NotificationEventType.CommentReplyCreated, 1, OccurredAt,
        ActorUserId, ActorDisplaySnapshot, RecipientUserId,
        NotificationTargetType.Comment, ReplyCommentId,
        NotificationSourceAggregateType.Comment, ReplyCommentId, 1, Payload);
}

public sealed record CommentLikeNotificationEvent(
    DateTimeOffset OccurredAt,
    Guid ActorUserId,
    string? ActorDisplaySnapshot,
    Guid RecipientUserId,
    Guid CommentLikeId,
    Guid CommentId,
    CommentNotificationPayload Payload) : INotificationProducerEvent
{
    public NotificationEventIntent ToIntent() => new(
        NotificationEventType.CommentLikeCreated, 1, OccurredAt,
        ActorUserId, ActorDisplaySnapshot, RecipientUserId,
        NotificationTargetType.Comment, CommentId,
        NotificationSourceAggregateType.CommentLike, CommentLikeId, 1, Payload);
}

public sealed record CreatorContentCommentNotificationEvent(
    DateTimeOffset OccurredAt,
    Guid ActorUserId,
    string? ActorDisplaySnapshot,
    Guid RecipientUserId,
    Guid CommentId,
    CommentNotificationPayload Payload) : INotificationProducerEvent
{
    public NotificationEventIntent ToIntent() => new(
        NotificationEventType.CreatorContentCommentCreated, 1, OccurredAt,
        ActorUserId, ActorDisplaySnapshot, RecipientUserId,
        NotificationTargetType.Comment, CommentId,
        NotificationSourceAggregateType.Comment, CommentId, 1, Payload);
}

public sealed record CreatorFollowNotificationEvent(
    DateTimeOffset OccurredAt,
    Guid ActorUserId,
    string? ActorDisplaySnapshot,
    Guid RecipientUserId,
    Guid CreatorFollowId,
    Guid CreatorProfileId) : INotificationProducerEvent
{
    public NotificationEventIntent ToIntent() => new(
        NotificationEventType.CreatorFollowCreated, 1, OccurredAt,
        ActorUserId, ActorDisplaySnapshot, RecipientUserId,
        NotificationTargetType.CreatorProfile, CreatorProfileId,
        NotificationSourceAggregateType.CreatorFollow, CreatorFollowId, 1,
        new FollowNotificationPayload());
}

public sealed record ModerationReportResolvedNotificationEvent(
    DateTimeOffset OccurredAt,
    Guid RecipientUserId,
    Guid ReportId,
    int ReportVersion,
    NotificationOutcomeCode Outcome,
    string? TargetTitle = null,
    NotificationRouteDescriptor? Route = null) : INotificationProducerEvent
{
    public NotificationEventIntent ToIntent() => new(
        NotificationEventType.ModerationReportResolved, 1, OccurredAt,
        null, null, RecipientUserId,
        NotificationTargetType.ModerationReport, ReportId,
        NotificationSourceAggregateType.ModerationReport, ReportId, ReportVersion,
        new ModerationNotificationPayload(Outcome, TargetTitle, Route));
}

public sealed record ModerationVisibilityChangedNotificationEvent(
    DateTimeOffset OccurredAt,
    Guid RecipientUserId,
    Guid OperationId,
    NotificationTargetType TargetType,
    Guid TargetId,
    NotificationOutcomeCode Outcome,
    string? TargetTitle = null,
    NotificationRouteDescriptor? Route = null) : INotificationProducerEvent
{
    public NotificationEventIntent ToIntent() => new(
        NotificationEventType.ModerationVisibilityChanged, 1, OccurredAt,
        null, null, RecipientUserId,
        TargetType, TargetId,
        NotificationSourceAggregateType.ModerationOperation, OperationId, 1,
        new ModerationNotificationPayload(Outcome, TargetTitle, Route));
}

public sealed record NotificationOutboxWriteResult(Guid EventId, bool Inserted);

public interface INotificationOutboxWriter
{
    Task<NotificationOutboxWriteResult> AddAsync(
        NotificationEventIntent intent,
        CancellationToken cancellationToken = default);
}

public sealed record NotificationItemResponse(
    Guid Id,
    NotificationEventType Type,
    string? ActorDisplayName,
    string? TargetTitle,
    string? TargetRoute,
    NotificationOutcomeCode? Outcome,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

public sealed record NotificationPageResponse(
    IReadOnlyList<NotificationItemResponse> Items,
    string? NextCursor);

public sealed record NotificationUnreadCountResponse(long UnreadCount);

public interface INotificationService
{
    Task<NotificationPageResponse> GetFeedAsync(
        Guid recipientUserId,
        NotificationFeedFilter filter,
        int pageSize,
        string? cursor,
        CancellationToken cancellationToken = default);

    Task<NotificationUnreadCountResponse> GetUnreadCountAsync(
        Guid recipientUserId,
        CancellationToken cancellationToken = default);

    Task MarkReadAsync(
        Guid recipientUserId,
        Guid notificationId,
        CancellationToken cancellationToken = default);

    Task MarkAllReadAsync(
        Guid recipientUserId,
        DateTimeOffset requestCutoffUtc,
        CancellationToken cancellationToken = default);
}

public sealed record NotificationCursorPosition(DateTimeOffset CreatedAt, Guid Id);

public interface INotificationCursorCodec
{
    string Encode(
        Guid recipientUserId,
        NotificationFeedFilter filter,
        int pageSize,
        NotificationCursorPosition position);

    NotificationCursorPosition Decode(
        string cursor,
        Guid recipientUserId,
        NotificationFeedFilter filter,
        int pageSize);
}

public sealed record ClaimedNotificationEvent(
    Guid EventId,
    Guid OwnerId,
    Guid? ActorUserId,
    Guid RecipientUserId);

public interface INotificationWorkerStore
{
    Task<IReadOnlyList<ClaimedNotificationEvent>> ClaimAsync(
        Guid ownerId,
        int batchSize,
        TimeSpan leaseDuration,
        int maximumAttempts,
        CancellationToken cancellationToken);

    Task<int> RenewLeasesAsync(
        Guid ownerId,
        IReadOnlyCollection<Guid> eventIds,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken);

    Task ProcessClaimedAsync(
        ClaimedNotificationEvent claimed,
        TimeSpan leaseDuration,
        IReadOnlyList<TimeSpan> retrySchedule,
        int maximumAttempts,
        CancellationToken cancellationToken);

    Task ProcessClaimedLaneAsync(
        IReadOnlyList<ClaimedNotificationEvent> claimed,
        TimeSpan leaseDuration,
        IReadOnlyList<TimeSpan> retrySchedule,
        int maximumAttempts,
        CancellationToken cancellationToken,
        bool keepConnectionOpen = false);
}

public interface INotificationTelemetry
{
    void RecordProcessed(NotificationEventType eventType, NotificationProcessingOutcome outcome);
    void RecordMaterialization(NotificationEventType eventType, TimeSpan duration);
    void RecordRetry(NotificationEventType eventType, int attempt);
    void RecordDeadLetter(NotificationEventType eventType, string errorCode);
    void RecordDuplicate(NotificationEventType eventType);
    void RecordSuppression(NotificationEventType eventType, string reason);
    void RecordCursorFailure(string reason);
    void RecordRateLimit(string policy, string outcome);
    void RecordFeed(TimeSpan duration, int responseBytes);
    void RecordUnread(TimeSpan duration);
    void RecordMarkOne(string outcome);
    void RecordMarkAll(long affectedRows);
    void RecordPrivacy(int inboxRows, int outboxRows);
    void RecordPrivacyFailure(string operation);
    void RecordWorkerBatch(int size, TimeSpan duration);
    void SetBacklog(long pending, double oldestAgeSeconds, long deadLetters);
    void RecordProducer(NotificationEventType eventType, string outcome);
}
