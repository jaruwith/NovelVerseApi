using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.NovelContent.Requests;

public sealed record ReplaceNovelContentRequest(IReadOnlyCollection<NovelContentBlockRequest>? Blocks);

public sealed record NovelContentBlockRequest(
    EpisodeContentBlockType Type,
    string? TextContent = null,
    Guid? MediaAssetId = null);
