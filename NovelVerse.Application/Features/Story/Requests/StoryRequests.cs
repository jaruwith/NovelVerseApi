using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Story.Requests;

public sealed record CreateStoryRequest(
    string Title,
    string? Slug = null,
    string? Synopsis = null,
    string LanguageCode = "th",
    StoryVisibility Visibility = StoryVisibility.Public,
    ContentRating ContentRating = ContentRating.General,
    Guid? CoverMediaAssetId = null,
    IReadOnlyCollection<Guid>? CategoryIds = null,
    IReadOnlyCollection<string>? Tags = null,
    StoryType StoryType = StoryType.Novel,
    ReadingMode ReadingMode = ReadingMode.Vertical);

public sealed record UpdateStoryRequest(
    string Title,
    string? Slug,
    string? Synopsis,
    string LanguageCode,
    StoryVisibility Visibility,
    ContentRating ContentRating,
    Guid? CoverMediaAssetId,
    IReadOnlyCollection<Guid>? CategoryIds,
    IReadOnlyCollection<string>? Tags,
    StoryType? StoryType = null,
    ReadingMode? ReadingMode = null);

public sealed record CreatorStoryListRequest(
    StoryStatus? Status = null,
    int Page = 1,
    int PageSize = 20);

public sealed record PublicStoryListRequest(
    string? Q = null,
    string? CategorySlug = null,
    string? Tag = null,
    string? CreatorSlug = null,
    string? LanguageCode = null,
    ContentRating? ContentRating = null,
    StoryType? StoryType = null,
    string Sort = "LATEST",
    int Page = 1,
    int PageSize = 20);
