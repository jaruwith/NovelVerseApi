using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Comment.Responses;

public sealed record CommunityTargetResponse(
    string Kind,
    string CreatorSlug,
    string StorySlug,
    string? EpisodeSlug);

public sealed record CommentAuthorResponse(
    string DisplayName,
    string? CreatorSlug,
    bool IsCreator);

public sealed record CommentResponse(
    Guid Id,
    Guid? ParentCommentId,
    string? Body,
    bool IsSpoiler,
    bool IsTombstone,
    CommentAuthorResponse? Author,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? EditedAt,
    DateTimeOffset? DeletedAt,
    bool IsOwnedByViewer,
    bool CanEdit,
    bool CanDelete,
    string? EditTag,
    int LikeCount,
    bool IsLikedByViewer,
    bool CanLike,
    int ReplyCount);

public sealed record CommentLikeResponse(
    Guid CommentId,
    int LikeCount,
    bool IsLikedByViewer,
    bool CanLike);

public sealed record CommentPageResponse(
    CommunityTargetResponse Target,
    IReadOnlyList<CommentResponse> Items,
    string? NextCursor,
    bool HasMore,
    CommentSort Sort,
    int PageSize);

public sealed record CreateCommentResult(CommentResponse Comment, bool IsReplay);
