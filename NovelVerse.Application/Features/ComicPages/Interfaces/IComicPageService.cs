using NovelVerse.Application.Features.ComicPages.Requests;
using NovelVerse.Application.Features.ComicPages.Responses;

namespace NovelVerse.Application.Features.ComicPages.Interfaces;

public interface IComicPageService
{
    Task<ComicPagesResponse> GetCreatorAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<ComicPagesResponse> ReplaceAsync(Guid userId, Guid storyId, Guid episodeId,
        ReplaceComicPagesRequest request, CancellationToken ct);
    Task<ComicPagesResponse> GetPublicAsync(string creatorSlug, string storySlug,
        string episodeSlug, CancellationToken ct);
}
