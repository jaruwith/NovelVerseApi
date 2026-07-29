using NovelVerse.Application.Features.VideoContent.Requests;
using NovelVerse.Application.Features.VideoContent.Responses;

namespace NovelVerse.Application.Features.VideoContent.Interfaces;

public interface IVideoContentService
{
    Task<VideoContentResponse?> GetCreatorAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<VideoContentResponse> ReplaceAsync(Guid userId, Guid storyId, Guid episodeId,
        ReplaceVideoContentRequest request, CancellationToken ct);
    Task<VideoContentResponse> GetPublicAsync(string creatorSlug, string storySlug,
        string episodeSlug, CancellationToken ct);
}
