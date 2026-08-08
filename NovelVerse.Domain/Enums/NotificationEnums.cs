namespace NovelVerse.Domain.Enums;

public enum NotificationEventType
{
    CommentReplyCreated,
    CommentLikeCreated,
    CreatorContentCommentCreated,
    CreatorFollowCreated,
    ModerationReportResolved,
    ModerationVisibilityChanged
}

public enum NotificationTargetType
{
    Comment,
    Story,
    Episode,
    CreatorProfile,
    UserProfile,
    ModerationReport
}

public enum NotificationSourceAggregateType
{
    Comment,
    CommentLike,
    CreatorFollow,
    ModerationReport,
    ModerationOperation
}

public enum NotificationOutcomeCode
{
    Dismissed,
    ActionTaken,
    Hidden,
    Restored
}

public enum NotificationProcessingOutcome
{
    Materialized,
    Suppressed
}
