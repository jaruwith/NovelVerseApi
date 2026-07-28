using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Story.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using StoryEntity = NovelVerse.Domain.Entities.Story;
using EpisodeEntity = NovelVerse.Domain.Entities.Episode;

namespace NovelVerse.Application.Features.ReaderState;

public sealed record UpsertReadingProgressRequest(Guid StoryId, Guid EpisodeId);
public sealed record LibraryStoryResponse(
    Guid StoryId, string Title, string StorySlug, string CreatorSlug, string CreatorDisplayName,
    string? Synopsis, StoryType StoryType, string? CoverUrl,
    IReadOnlyCollection<CategoryResponse> Categories, DateTimeOffset BookmarkedAt,
    bool IsAvailable, string? UnavailableReason);
public sealed record ReadingProgressResponse(
    Guid StoryId, string StoryTitle, string StorySlug, string CreatorSlug,
    StoryType StoryType, Guid EpisodeId, string EpisodeTitle, string EpisodeSlug,
    DateTimeOffset LastAccessedAt);

public interface IReaderStateService
{
    Task<LibraryStoryResponse> AddBookmarkAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task RemoveBookmarkAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<PagedResponse<LibraryStoryResponse>> LibraryAsync(Guid userId, int page, int pageSize, CancellationToken ct);
    Task<ReadingProgressResponse> UpsertProgressAsync(Guid userId, UpsertReadingProgressRequest request, CancellationToken ct);
    Task<PagedResponse<ReadingProgressResponse>> ProgressAsync(Guid userId, int page, int pageSize, CancellationToken ct);
    Task<ReadingProgressResponse> ProgressAsync(Guid userId, Guid storyId, CancellationToken ct);
}

public interface IReaderStateQuery
{
    Task<UserStatus?> UserStatusAsync(Guid userId, CancellationToken ct);
    Task<StoryEntity?> PublicStoryAsync(Guid storyId, CancellationToken ct);
    Task<EpisodeEntity?> PublicEpisodeAsync(Guid storyId, Guid episodeId, CancellationToken ct);
    Task<StoryBookmark?> BookmarkAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<ReadingProgress?> ProgressEntityAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<LibraryStoryResponse?> BookmarkResponseAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<ReadingProgressResponse?> ProgressResponseAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<(IReadOnlyCollection<LibraryStoryResponse>, long)> LibraryAsync(Guid userId, int page, int pageSize, CancellationToken ct);
    Task<(IReadOnlyCollection<ReadingProgressResponse>, long)> ProgressAsync(Guid userId, int page, int pageSize, CancellationToken ct);
    void Add(StoryBookmark bookmark);
    void Add(ReadingProgress progress);
    void Remove(StoryBookmark bookmark);
}

public interface IReaderStateUnitOfWork
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct);
}
