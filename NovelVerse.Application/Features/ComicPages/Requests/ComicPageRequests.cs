namespace NovelVerse.Application.Features.ComicPages.Requests;

public sealed record ReplaceComicPagesRequest(IReadOnlyCollection<ComicPageRequest>? Pages);
public sealed record ComicPageRequest(Guid MediaAssetId);
