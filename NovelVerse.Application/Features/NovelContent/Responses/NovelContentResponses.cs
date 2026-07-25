using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.NovelContent.Responses;

public sealed record NovelContentBlockResponse(
    Guid Id,
    EpisodeContentBlockType Type,
    int SortOrder,
    string? TextContent,
    Guid? MediaAssetId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record NovelContentResponse(
    Guid EpisodeId,
    int WordCount,
    IReadOnlyCollection<NovelContentBlockResponse> Blocks);
