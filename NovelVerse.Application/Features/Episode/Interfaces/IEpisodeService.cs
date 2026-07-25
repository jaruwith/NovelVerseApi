using NovelVerse.Application.Common.Pagination;
using NovelVerse.Application.Features.Episode.Requests;
using NovelVerse.Application.Features.Episode.Responses;

namespace NovelVerse.Application.Features.Episode.Interfaces;

public interface IEpisodeService
{
    Task<CreatorEpisodeResponse> CreateAsync(Guid userId, Guid storyId, CreateEpisodeRequest request, CancellationToken ct);
    Task<PagedResponse<CreatorEpisodeResponse>> CreatorListAsync(Guid userId, Guid storyId, int page, int pageSize, CancellationToken ct);
    Task<CreatorEpisodeResponse> CreatorDetailAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<CreatorEpisodeResponse> UpdateAsync(Guid userId, Guid storyId, Guid episodeId, UpdateEpisodeRequest request, CancellationToken ct);
    Task<CreatorEpisodeResponse> PublishAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<CreatorEpisodeResponse> ArchiveAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<CreatorEpisodeResponse> RestoreAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<IReadOnlyCollection<CreatorEpisodeResponse>> ReorderAsync(Guid userId, Guid storyId, ReorderEpisodesRequest request, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<PagedResponse<PublicEpisodeResponse>> PublicListAsync(string creatorSlug, string storySlug, int page, int pageSize, CancellationToken ct);
    Task<PublicEpisodeResponse> PublicDetailAsync(string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct);
}
