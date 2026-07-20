namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface IIdentityUnitOfWork
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken);
}
