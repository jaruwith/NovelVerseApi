namespace NovelVerse.Application.Features.Media.Interfaces;

public interface IMediaStorage
{
    Task SaveAsync(string storageKey, Stream source, CancellationToken ct);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken ct);
    Task DeleteAsync(string storageKey, CancellationToken ct);
    Task<bool> ExistsAsync(string storageKey, CancellationToken ct);
}
