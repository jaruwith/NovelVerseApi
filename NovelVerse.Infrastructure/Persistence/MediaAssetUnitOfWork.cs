using NovelVerse.Application.Features.Media.Interfaces;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class MediaAssetUnitOfWork(NovelVerseDbContext db) : IMediaAssetUnitOfWork
{
    public async Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await operation(ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
