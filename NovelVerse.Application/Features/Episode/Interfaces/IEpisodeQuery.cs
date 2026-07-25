using NovelVerse.Domain.Entities;
using EpisodeEntity = NovelVerse.Domain.Entities.Episode;
using StoryEntity = NovelVerse.Domain.Entities.Story;

namespace NovelVerse.Application.Features.Episode.Interfaces;

public interface IEpisodeQuery
{
    Task<(User? User, UserProfile? Profile)> GetCreatorAsync(Guid userId, CancellationToken ct);
    Task<StoryEntity?> FindOwnedStoryAsync(Guid userId, Guid storyId, CancellationToken ct);
    Task<EpisodeEntity?> FindOwnedAsync(Guid userId, Guid storyId, Guid episodeId, CancellationToken ct);
    Task<bool> SlugExistsAsync(Guid storyId, string slug, Guid? exceptId, CancellationToken ct);
    Task<bool> NumberExistsAsync(Guid storyId, int number, Guid? exceptId, CancellationToken ct);
    Task<int> NextSortOrderAsync(Guid storyId, CancellationToken ct);
    void Add(EpisodeEntity episode);
    Task<(IReadOnlyCollection<EpisodeEntity> Items, long Total)> CreatorListAsync(Guid storyId, int page, int pageSize, CancellationToken ct);
    Task<IReadOnlyCollection<EpisodeEntity>> AllActiveAsync(Guid storyId, CancellationToken ct);
    Task<(IReadOnlyCollection<EpisodeEntity> Items, long Total)> PublicListAsync(string creatorSlug, string storySlug, int page, int pageSize, CancellationToken ct);
    Task<bool> PublishedStoryExistsAsync(string creatorSlug, string storySlug, CancellationToken ct);
    Task<EpisodeEntity?> PublicDetailAsync(string creatorSlug, string storySlug, string episodeSlug, CancellationToken ct);
}
