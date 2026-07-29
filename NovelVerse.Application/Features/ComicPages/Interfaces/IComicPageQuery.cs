using NovelVerse.Domain.Entities;
using EpisodeEntity = NovelVerse.Domain.Entities.Episode;

namespace NovelVerse.Application.Features.ComicPages.Interfaces;

public interface IComicPageQuery
{
    Task<(User? User, UserProfile? Profile)> GetCreatorAsync(Guid userId, CancellationToken ct);
    Task<EpisodeEntity?> FindOwnedAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<EpisodeEntity?> FindPublicAsync(string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct);
    void RemoveRange(IEnumerable<ComicPage> pages);
    void AddRange(IEnumerable<ComicPage> pages);
}
