namespace NovelVerse.Application.Features.ComicPages.Responses;

public sealed record ComicPageResponse(Guid Id, int SortOrder, Guid MediaAssetId,
    string MediaUrl, int Width, int Height, string MimeType,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed record ComicPagesResponse(Guid EpisodeId, IReadOnlyCollection<ComicPageResponse> Pages);
