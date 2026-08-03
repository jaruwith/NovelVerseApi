namespace NovelVerse.Domain.Enums;

public enum ModerationTargetType { Story, Episode, User, Comment }
public enum ModerationReason
{
    Spam, Copyright, Harassment, Hate, SexualContent, Violence,
    SelfHarm, Misinformation, Impersonation, Privacy, Other
}
public enum ModerationReportStatus { Open, UnderReview, ActionTaken, Dismissed }
public enum ModerationVisibility { Visible, Hidden }
public enum UserRole { User, Moderator }
public enum ModerationAuditAction
{
    ReportAssigned, ReportReviewStarted, ReportDismissed, ReportActionTaken,
    StoryHidden, StoryRestored, EpisodeHidden, EpisodeRestored,
    UserProfileHidden, UserProfileRestored,
    CommentHidden, CommentRestored
}
