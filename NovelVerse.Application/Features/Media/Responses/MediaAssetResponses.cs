using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Media.Responses;

public sealed record MediaAssetResponse(Guid Id, MediaAssetPurpose Purpose, string MimeType,
    long SizeBytes, int Width, int Height, MediaAssetStatus Status, DateTimeOffset CreatedAt,
    string ContentUrl);

public sealed record MediaContent(Stream Stream, string MimeType, long SizeBytes);
