using Microsoft.EntityFrameworkCore;
using Npgsql;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.ReaderState;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class ReaderStateUnitOfWork(NovelVerseDbContext db) : IReaderStateUnitOfWork
{
    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var result = await operation(ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await transaction.RollbackAsync(ct);
            throw new ConflictException("Reader state already exists.");
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }
}
