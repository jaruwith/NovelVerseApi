using NovelVerse.Domain.Entities;
using EpisodeEntity = NovelVerse.Domain.Entities.Episode;
using VideoContentEntity = NovelVerse.Domain.Entities.VideoContent;

namespace NovelVerse.Application.Features.VideoContent.Interfaces;

public interface IVideoContentQuery
{
    Task<(User? User, UserProfile? Profile)> GetCreatorAsync(Guid userId, CancellationToken ct);
    Task<EpisodeEntity?> FindOwnedAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<EpisodeEntity?> FindPublicAsync(string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct);
    void Add(VideoContentEntity content);
    void Remove(VideoContentEntity content);
}
