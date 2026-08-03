using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Comment.DTO;

public enum CommunityTargetKind
{
    Story,
    Episode
}

public sealed record CommunityTargetIdentity(
    CommunityTargetKind Kind,
    string CreatorSlug,
    string StorySlug,
    string? EpisodeSlug)
{
    public static CommunityTargetIdentity Story(string creatorSlug, string storySlug) =>
        new(CommunityTargetKind.Story, creatorSlug, storySlug, null);

    public static CommunityTargetIdentity Episode(
        string creatorSlug,
        string storySlug,
        string episodeSlug) =>
        new(CommunityTargetKind.Episode, creatorSlug, storySlug, episodeSlug);
}

public sealed record CommentCursorPosition(DateTimeOffset CreatedAt, Guid Id);

public sealed record CommunityCreateCommand(
    Guid CommentId,
    Guid ActorUserId,
    CommunityTargetIdentity? Target,
    Guid? ParentCommentId,
    string Body,
    bool IsSpoiler,
    byte[] IdempotencyKeyHash,
    byte[] RequestHash,
    DateTimeOffset Now);

public sealed record CommunityEditCommand(
    Guid CommentId,
    Guid ActorUserId,
    int ExpectedVersion,
    string Body,
    bool IsSpoiler,
    DateTimeOffset Now);

public sealed record CommunityDeleteCommand(
    Guid CommentId,
    Guid ActorUserId,
    int ExpectedVersion,
    DateTimeOffset Now);

public sealed record CommunityPageData(
    CommunityTargetResponse Target,
    IReadOnlyList<CommentResponse> Items);
