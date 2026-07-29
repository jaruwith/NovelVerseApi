using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Media.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class MediaAssetQuery(NovelVerseDbContext db) : IMediaAssetQuery
{
    public Task<User?> FindUserAsync(Guid userId, CancellationToken ct) =>
        db.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);

    public Task<MediaAsset?> FindOwnedAsync(Guid id, Guid ownerUserId, CancellationToken ct) =>
        db.MediaAssets.SingleOrDefaultAsync(x => x.Id == id && x.OwnerUserId == ownerUserId, ct);

    public Task<MediaAsset?> FindActiveAsync(Guid id, CancellationToken ct) =>
        db.MediaAssets.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == id && x.Status == MediaAssetStatus.Active && x.DeletedAt == null, ct);

    public async Task<IReadOnlyDictionary<Guid, MediaAsset>> FindActiveAsync(
        IEnumerable<Guid> ids, CancellationToken ct)
    {
        var unique = ids.Distinct().ToArray();
        return await db.MediaAssets.AsNoTracking()
            .Where(x => unique.Contains(x.Id) && x.Status == MediaAssetStatus.Active && x.DeletedAt == null)
            .ToDictionaryAsync(x => x.Id, ct);
    }

    public async Task<bool> IsReferencedAsync(Guid id, CancellationToken ct)
    {
        if (await db.EpisodeContentBlocks.AnyAsync(x => x.MediaAssetId == id, ct)) return true;
        if (await db.ComicPages.AnyAsync(x => x.MediaAssetId == id, ct)) return true;
        if (await db.Stories.AnyAsync(x => x.CoverMediaAssetId == id, ct)) return true;
        return await db.UserProfiles.AnyAsync(x => x.AvatarMediaAssetId == id, ct);
    }

    public void Add(MediaAsset asset) => db.MediaAssets.Add(asset);
}
