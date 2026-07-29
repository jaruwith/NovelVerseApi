using NovelVerse.Application.Features.Media.Responses;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Media.Interfaces;

public interface IMediaAssetService
{
    Task<MediaAssetResponse> UploadAsync(Guid userId, Stream file, long length,
        string originalFileName, string? declaredMimeType, MediaAssetPurpose purpose, CancellationToken ct);
    Task<MediaAssetResponse> GetOwnedAsync(Guid userId, Guid id, CancellationToken ct);
    Task<MediaContent> GetContentAsync(Guid id, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid id, CancellationToken ct);
}
