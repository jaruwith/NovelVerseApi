using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Story.Responses;

public sealed record CategoryResponse(
    Guid Id,
    string Code,
    string Name,
    string Slug,
    bool IsActive,
    int SortOrder);

public sealed record TagResponse(Guid Id, string Name, string Slug);

public record StorySummaryResponse(
    Guid Id,
    string Title,
    string Slug,
    string? Synopsis,
    string LanguageCode,
    StoryStatus Status,
    StoryVisibility Visibility,
    ContentRating ContentRating,
    Guid? CoverMediaAssetId,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    StoryType StoryType,
    ReadingMode ReadingMode);

public sealed record StoryResponse(
    Guid Id,
    string Title,
    string Slug,
    string? Synopsis,
    string LanguageCode,
    StoryStatus Status,
    StoryVisibility Visibility,
    ContentRating ContentRating,
    Guid? CoverMediaAssetId,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyCollection<CategoryResponse> Categories,
    IReadOnlyCollection<TagResponse> Tags,
    StoryType StoryType,
    ReadingMode ReadingMode) : StorySummaryResponse(
        Id, Title, Slug, Synopsis, LanguageCode, Status, Visibility, ContentRating,
        CoverMediaAssetId, PublishedAt, ArchivedAt, CreatedAt, UpdatedAt, StoryType, ReadingMode);

public sealed record PublicStoryResponse(
    Guid Id,
    string CreatorSlug,
    string CreatorDisplayName,
    string Title,
    string Slug,
    string? Synopsis,
    string LanguageCode,
    StoryVisibility Visibility,
    ContentRating ContentRating,
    Guid? CoverMediaAssetId,
    string? CoverUrl,
    DateTimeOffset PublishedAt,
    DateTimeOffset UpdatedAt,
    int PublishedEpisodeCount,
    Guid? LatestPublishedEpisodeId,
    string? LatestPublishedEpisodeSlug,
    string? LatestPublishedEpisodeTitle,
    DateTimeOffset? LatestPublishedEpisodeAt,
    IReadOnlyCollection<CategoryResponse> Categories,
    IReadOnlyCollection<TagResponse> Tags,
    StoryType StoryType,
    ReadingMode ReadingMode);
