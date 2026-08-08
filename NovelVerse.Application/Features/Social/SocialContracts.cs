namespace NovelVerse.Application.Features.Social;

public sealed record SocialStateResponse(Guid TargetId, bool IsActive, DateTimeOffset UpdatedAt);
public sealed record SocialPrivacyResult(
    int StoryLikes = 0,
    int OutgoingFollows = 0,
    int IncomingFollows = 0,
    int OutgoingCommentLikes = 0,
    int IncomingCommentLikes = 0,
    int CommentsUnlinked = 0,
    int ReportsUnlinked = 0,
    int NotificationsDeleted = 0,
    int NotificationOutboxDeleted = 0,
    int NotificationActorsScrubbed = 0,
    int NotificationOutboxActorsScrubbed = 0);

public interface ISocialEngagementService
{
    Task<SocialStateResponse> LikeAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<SocialStateResponse> UnlikeAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<SocialStateResponse> FollowAsync(Guid userId, Guid creatorProfileId, CancellationToken ct);
    Task<SocialStateResponse> UnfollowAsync(Guid userId, Guid creatorProfileId, CancellationToken ct);
    Task<SocialStateResponse> FollowBySlugAsync(Guid userId, string slug, CancellationToken ct);
    Task<SocialStateResponse> UnfollowBySlugAsync(Guid userId, string slug, CancellationToken ct);
    Task<bool> IsLikedAsync(Guid? userId, Guid storyId, CancellationToken ct);
    Task<bool> IsFollowingAsync(Guid? userId, Guid creatorProfileId, CancellationToken ct);
    Task<bool> IsFollowingBySlugAsync(Guid? userId, string slug, CancellationToken ct);
}

public interface ISocialPrivacyService
{
    Task<SocialPrivacyResult> UnlinkUserAsync(Guid userId, CancellationToken ct = default);
}
