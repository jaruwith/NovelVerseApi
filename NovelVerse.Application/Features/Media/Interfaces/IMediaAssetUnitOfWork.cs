namespace NovelVerse.Application.Features.Media.Interfaces;

public interface IMediaAssetUnitOfWork
{
    Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken ct);
}
