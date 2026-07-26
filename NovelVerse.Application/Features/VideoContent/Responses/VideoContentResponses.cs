namespace NovelVerse.Application.Features.VideoContent.Responses;

public sealed record VideoContentResponse(Guid Id, Guid EpisodeId, string Provider,
    string VideoId, string OriginalUrl, string? Title, string ThumbnailUrl,
    int? DurationSeconds, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
