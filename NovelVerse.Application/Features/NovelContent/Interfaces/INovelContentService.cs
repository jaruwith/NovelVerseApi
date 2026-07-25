using NovelVerse.Application.Features.NovelContent.Requests;
using NovelVerse.Application.Features.NovelContent.Responses;

namespace NovelVerse.Application.Features.NovelContent.Interfaces;

public interface INovelContentService
{
    Task<NovelContentResponse> ReplaceAsync(Guid userId, Guid storyId, Guid episodeId,
        ReplaceNovelContentRequest request, CancellationToken ct);
    Task<NovelContentResponse> GetCreatorAsync(Guid userId, Guid storyId, Guid episodeId,
        CancellationToken ct);
    Task<NovelContentResponse> GetPublicAsync(string creatorSlug, string storySlug,
        string episodeSlug, CancellationToken ct);
}
