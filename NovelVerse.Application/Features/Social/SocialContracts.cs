namespace NovelVerse.Application.Features.Social;

public sealed record SocialStateResponse(Guid TargetId, bool IsActive, DateTimeOffset UpdatedAt);
public sealed record SocialPrivacyResult(int StoryLikes, int OutgoingFollows, int IncomingFollows);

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
