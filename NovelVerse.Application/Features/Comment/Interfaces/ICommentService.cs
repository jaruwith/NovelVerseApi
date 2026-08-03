using NovelVerse.Application.Features.Comment.DTO;
using NovelVerse.Application.Features.Comment.Requests;
using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Comment.Interfaces;

public interface ICommentService
{
    Task<CommentPageResponse> ListRootsAsync(
        CommunityTargetIdentity target,
        Guid? viewerUserId,
        CommentSort sort,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken);

    Task<CommentPageResponse> ListRepliesAsync(
        Guid rootCommentId,
        Guid? viewerUserId,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken);

    Task<CreateCommentResult> CreateRootAsync(
        Guid actorUserId,
        CommunityTargetIdentity target,
        CreateCommentRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken);

    Task<CreateCommentResult> CreateReplyAsync(
        Guid actorUserId,
        Guid rootCommentId,
        CreateCommentRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken);

    Task<CommentResponse> EditAsync(
        Guid actorUserId,
        Guid commentId,
        EditCommentRequest request,
        string ifMatch,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        Guid actorUserId,
        Guid commentId,
        string ifMatch,
        CancellationToken cancellationToken);
}

public interface ICommunityPersistence
{
    Task<CommunityPageData> ListRootsAsync(
        CommunityTargetIdentity target,
        Guid? viewerUserId,
        CommentSort sort,
        CommentCursorPosition? position,
        int take,
        CancellationToken cancellationToken);

    Task<CommunityPageData> ListRepliesAsync(
        Guid rootCommentId,
        Guid? viewerUserId,
        CommentCursorPosition? position,
        int take,
        CancellationToken cancellationToken);

    Task<CreateCommentResult> CreateRootAsync(
        CommunityCreateCommand command,
        CancellationToken cancellationToken);

    Task<CreateCommentResult> CreateReplyAsync(
        CommunityCreateCommand command,
        CancellationToken cancellationToken);

    Task<CommentResponse> EditAsync(
        CommunityEditCommand command,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        CommunityDeleteCommand command,
        CancellationToken cancellationToken);
}

public interface ICommentTextNormalizer
{
    string NormalizeAndValidate(string? body);
}

public interface ICommunityInteractionService
{
    Task<CommentLikeResponse> LikeAsync(Guid actorUserId, Guid commentId, CancellationToken cancellationToken);
    Task<CommentLikeResponse> UnlikeAsync(Guid actorUserId, Guid commentId, CancellationToken cancellationToken);
}
