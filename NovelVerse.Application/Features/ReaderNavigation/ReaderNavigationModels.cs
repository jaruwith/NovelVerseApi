using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.ReaderNavigation;

public sealed record CreatorEpisodeNavigationResponse(
    NavigationStorySummary Story,
    NavigationCurrentEpisodeSummary CurrentEpisode,
    NavigationAdjacentEpisodeSummary? PreviousEpisode,
    NavigationAdjacentEpisodeSummary? NextEpisode);

public sealed record NavigationStorySummary(
    Guid Id,
    string Title,
    string CreatorSlug,
    string Slug,
    StoryType StoryType);

public sealed record NavigationCurrentEpisodeSummary(
    Guid Id,
    string Title,
    string Slug,
    int EpisodeNumber,
    int SortOrder,
    EpisodeVisibility Visibility);

public sealed record NavigationAdjacentEpisodeSummary(
    string Title,
    string Slug,
    int EpisodeNumber);

public sealed record GetCreatorEpisodeNavigationQuery(
    string CreatorSlug,
    string StorySlug,
    string EpisodeSlug);

public interface ICreatorEpisodeNavigationReadStore
{
    Task<CreatorEpisodeNavigationResponse?> GetAsync(
        string creatorSlug,
        string storySlug,
        string episodeSlug,
        CancellationToken cancellationToken);
}
