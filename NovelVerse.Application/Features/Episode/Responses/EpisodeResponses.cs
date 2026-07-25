using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Episode.Responses;

public record CreatorEpisodeResponse(
    Guid Id, Guid StoryId, string Title, string Slug, int EpisodeNumber, int SortOrder,
    EpisodeStatus Status, EpisodeVisibility Visibility, string? Synopsis,
    DateTimeOffset? PublishedAt, DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int WordCount);

public sealed record PublicEpisodeResponse(
    Guid Id, string Title, string Slug, int EpisodeNumber, int SortOrder,
    EpisodeVisibility Visibility, string? Synopsis, DateTimeOffset PublishedAt,
    DateTimeOffset UpdatedAt, int WordCount);
