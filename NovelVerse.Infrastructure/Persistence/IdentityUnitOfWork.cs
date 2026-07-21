using Microsoft.EntityFrameworkCore;
using Npgsql;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Identity.Interfaces;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class IdentityUnitOfWork(NovelVerseDbContext dbContext) : IIdentityUnitOfWork
{
    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await operation(cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation
            })
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new ConflictException("A unique identity or profile value is already in use.");
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
