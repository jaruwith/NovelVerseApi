namespace NovelVerse.Application.Features.Comment.Requests;

public sealed record CreateCommentRequest(string Body, bool IsSpoiler = false);

public sealed record EditCommentRequest(string Body, bool IsSpoiler = false);
