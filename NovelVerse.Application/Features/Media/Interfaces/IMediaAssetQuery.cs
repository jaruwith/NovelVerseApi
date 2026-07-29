using NovelVerse.Domain.Entities;

namespace NovelVerse.Application.Features.Media.Interfaces;

public interface IMediaAssetQuery
{
    Task<User?> FindUserAsync(Guid userId, CancellationToken ct);
    Task<MediaAsset?> FindOwnedAsync(Guid id, Guid ownerUserId, CancellationToken ct);
    Task<MediaAsset?> FindActiveAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, MediaAsset>> FindActiveAsync(IEnumerable<Guid> ids, CancellationToken ct);
    Task<bool> IsReferencedAsync(Guid id, CancellationToken ct);
    void Add(MediaAsset asset);
}
