using NovelVerse.Domain.Enums;

namespace NovelVerse.Infrastructure.Notifications;

internal static class NotificationWireNames
{
    public static string EventType(NotificationEventType value) => value switch
    {
        NotificationEventType.CommentReplyCreated => "COMMENT_REPLY_CREATED",
        NotificationEventType.CommentLikeCreated => "COMMENT_LIKE_CREATED",
        NotificationEventType.CreatorContentCommentCreated => "CREATOR_CONTENT_COMMENT_CREATED",
        NotificationEventType.CreatorFollowCreated => "CREATOR_FOLLOW_CREATED",
        NotificationEventType.ModerationReportResolved => "MODERATION_REPORT_RESOLVED",
        NotificationEventType.ModerationVisibilityChanged => "MODERATION_VISIBILITY_CHANGED",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static NotificationEventType EventType(string value) => value switch
    {
        "COMMENT_REPLY_CREATED" => NotificationEventType.CommentReplyCreated,
        "COMMENT_LIKE_CREATED" => NotificationEventType.CommentLikeCreated,
        "CREATOR_CONTENT_COMMENT_CREATED" => NotificationEventType.CreatorContentCommentCreated,
        "CREATOR_FOLLOW_CREATED" => NotificationEventType.CreatorFollowCreated,
        "MODERATION_REPORT_RESOLVED" => NotificationEventType.ModerationReportResolved,
        "MODERATION_VISIBILITY_CHANGED" => NotificationEventType.ModerationVisibilityChanged,
        _ => throw new InvalidOperationException("Unsupported Notification event type.")
    };

    public static string TargetType(NotificationTargetType value) => value switch
    {
        NotificationTargetType.Comment => "COMMENT",
        NotificationTargetType.Story => "STORY",
        NotificationTargetType.Episode => "EPISODE",
        NotificationTargetType.CreatorProfile => "CREATOR_PROFILE",
        NotificationTargetType.UserProfile => "USER_PROFILE",
        NotificationTargetType.ModerationReport => "MODERATION_REPORT",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static NotificationTargetType TargetType(string value) => value switch
    {
        "COMMENT" => NotificationTargetType.Comment,
        "STORY" => NotificationTargetType.Story,
        "EPISODE" => NotificationTargetType.Episode,
        "CREATOR_PROFILE" => NotificationTargetType.CreatorProfile,
        "USER_PROFILE" => NotificationTargetType.UserProfile,
        "MODERATION_REPORT" => NotificationTargetType.ModerationReport,
        _ => throw new InvalidOperationException("Unsupported Notification target type.")
    };

    public static string SourceAggregateType(NotificationSourceAggregateType value) => value switch
    {
        NotificationSourceAggregateType.Comment => "COMMENT",
        NotificationSourceAggregateType.CommentLike => "COMMENT_LIKE",
        NotificationSourceAggregateType.CreatorFollow => "CREATOR_FOLLOW",
        NotificationSourceAggregateType.ModerationReport => "MODERATION_REPORT",
        NotificationSourceAggregateType.ModerationOperation => "MODERATION_OPERATION",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static NotificationSourceAggregateType SourceAggregateType(string value) => value switch
    {
        "COMMENT" => NotificationSourceAggregateType.Comment,
        "COMMENT_LIKE" => NotificationSourceAggregateType.CommentLike,
        "CREATOR_FOLLOW" => NotificationSourceAggregateType.CreatorFollow,
        "MODERATION_REPORT" => NotificationSourceAggregateType.ModerationReport,
        "MODERATION_OPERATION" => NotificationSourceAggregateType.ModerationOperation,
        _ => throw new InvalidOperationException("Unsupported Notification source aggregate type.")
    };

    public static string Outcome(NotificationOutcomeCode value) => value switch
    {
        NotificationOutcomeCode.Dismissed => "DISMISSED",
        NotificationOutcomeCode.ActionTaken => "ACTION_TAKEN",
        NotificationOutcomeCode.Hidden => "HIDDEN",
        NotificationOutcomeCode.Restored => "RESTORED",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static NotificationOutcomeCode Outcome(string value) => value switch
    {
        "DISMISSED" => NotificationOutcomeCode.Dismissed,
        "ACTION_TAKEN" => NotificationOutcomeCode.ActionTaken,
        "HIDDEN" => NotificationOutcomeCode.Hidden,
        "RESTORED" => NotificationOutcomeCode.Restored,
        _ => throw new InvalidOperationException("Unsupported Notification outcome.")
    };

    public static string ProcessingOutcome(NotificationProcessingOutcome value) => value switch
    {
        NotificationProcessingOutcome.Materialized => "MATERIALIZED",
        NotificationProcessingOutcome.Suppressed => "SUPPRESSED",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static NotificationProcessingOutcome ProcessingOutcome(string value) => value switch
    {
        "MATERIALIZED" => NotificationProcessingOutcome.Materialized,
        "SUPPRESSED" => NotificationProcessingOutcome.Suppressed,
        _ => throw new InvalidOperationException("Unsupported Notification processing outcome.")
    };
}
