using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Episode.Requests;

public sealed record CreateEpisodeRequest(
    string Title, int EpisodeNumber, int? SortOrder = null, string? Slug = null,
    string? Synopsis = null, EpisodeVisibility Visibility = EpisodeVisibility.Public);

public sealed record UpdateEpisodeRequest(
    string Title, string? Slug, int EpisodeNumber, int SortOrder,
    EpisodeVisibility Visibility, string? Synopsis = null);

public sealed record ReorderEpisodesRequest(IReadOnlyCollection<Guid> EpisodeIds);
