using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Application.Features.Story.Responses;
using StoryEntity = NovelVerse.Domain.Entities.Story;

namespace NovelVerse.Application.Features.Story.Interfaces;

public interface IStoryQuery
{
    Task<(User? User, UserProfile? Profile)> GetCreatorAsync(Guid userId, CancellationToken ct);
    Task<StoryEntity?> FindOwnedAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<bool> SlugExistsAsync(string slug, Guid? exceptStoryId, CancellationToken ct);
    Task<IReadOnlyCollection<Category>> GetCategoriesAsync(IEnumerable<Guid> ids, CancellationToken ct);
    Task<IReadOnlyCollection<Category>> GetActiveCategoriesAsync(CancellationToken ct);
    Task<Tag?> FindTagAsync(string normalizedName, CancellationToken ct);
    void Add(StoryEntity story); void Add(Tag tag); void Add(StoryCategory join); void Add(StoryTag join);
    void RemoveCategories(IEnumerable<StoryCategory> joins); void RemoveTags(IEnumerable<StoryTag> joins);
    Task<(IReadOnlyCollection<StorySummaryResponse> Items, long Total)> CreatorListAsync(
        Guid userId, StoryStatus? status, int page, int pageSize, CancellationToken ct);
    Task<(IReadOnlyCollection<PublicStoryResponse> Items, long Total)> PublicListAsync(
        string? q, string? categorySlug, string? tag, string? creatorSlug,
        string? languageCode, ContentRating? rating, StoryType? storyType, string sort,
        int page, int pageSize, CancellationToken ct);
    Task<PublicStoryResponse?> PublicDetailAsync(string creatorSlug, string storySlug, CancellationToken ct);
}

public interface IStoryUnitOfWork
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct);
}
