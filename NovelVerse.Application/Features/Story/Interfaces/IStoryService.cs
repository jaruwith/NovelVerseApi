using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Story.Requests;
using NovelVerse.Application.Features.Story.Responses;

namespace NovelVerse.Application.Features.Story.Interfaces;

public interface IStoryService
{
    Task<StoryResponse> CreateAsync(Guid userId, CreateStoryRequest request, CancellationToken ct);
    Task<PagedResponse<StorySummaryResponse>> GetCreatorListAsync(Guid userId, CreatorStoryListRequest request, CancellationToken ct);
    Task<StoryResponse> GetCreatorAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<StoryResponse> UpdateAsync(Guid userId, Guid storyId, UpdateStoryRequest request, CancellationToken ct);
    Task<StoryResponse> PublishAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<StoryResponse> ArchiveAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<StoryResponse> RestoreAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<PagedResponse<PublicStoryResponse>> GetPublicListAsync(PublicStoryListRequest request, CancellationToken ct);
    Task<PublicStoryResponse> GetPublicAsync(string creatorSlug, string storySlug, CancellationToken ct);
    Task<IReadOnlyCollection<CategoryResponse>> GetCategoriesAsync(CancellationToken ct);
}
