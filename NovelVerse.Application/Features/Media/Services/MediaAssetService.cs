using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Media.Interfaces;
using NovelVerse.Application.Features.Media.Responses;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Media.Services;

public sealed class MediaAssetService(
    IMediaAssetQuery query,
    IMediaAssetUnitOfWork unitOfWork,
    IMediaStorage storage,
    IImageInspector inspector,
    IOptions<MediaStorageOptions> options) : IMediaAssetService
{
    private readonly MediaStorageOptions _options = options.Value;

    public async Task<MediaAssetResponse> UploadAsync(Guid userId, Stream file, long length,
        string originalFileName, string? declaredMimeType, MediaAssetPurpose purpose, CancellationToken ct)
    {
        var user = await query.FindUserAsync(userId, ct);
        if (user?.Status != UserStatus.Active)
            throw new ForbiddenException("An ACTIVE user account is required.");
        if (length <= 0) throw Field("file", "A non-empty image file is required.");
        if (length > _options.MaxFileSizeBytes) throw Field("file", "The image exceeds the configured file-size limit.");
        if (!Enum.IsDefined(purpose)) throw Field("purpose", "The media purpose is unsupported.");

        await using var buffered = new MemoryStream(capacity: length <= int.MaxValue ? (int)length : 0);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await file.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > _options.MaxFileSizeBytes)
                throw Field("file", "The image exceeds the configured file-size limit.");
            hash.AppendData(buffer, 0, read);
            await buffered.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        if (total == 0) throw Field("file", "A non-empty image file is required.");
        buffered.Position = 0;
        InspectedImage image;
        try { image = await inspector.InspectAsync(buffered, ct); }
        catch (ValidationException) { throw; }
        catch { throw Field("file", "The file is not a valid supported image."); }
        if (!_options.AllowedMimeTypes.Contains(image.MimeType, StringComparer.OrdinalIgnoreCase))
            throw Field("file", "Only JPEG, PNG, and WebP images are supported.");
        if (!string.Equals(declaredMimeType, image.MimeType, StringComparison.OrdinalIgnoreCase))
            throw Field("file", "The declared Content-Type does not match the image content.");
        if (image.Width > _options.MaxWidth || image.Height > _options.MaxHeight)
            throw Field("file", "The image dimensions exceed the configured limit.");

        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var storageKey = FormattableString.Invariant($"{now:yyyy}/{now:MM}/{id:N}.{image.Extension}");
        var safeName = Path.GetFileName(originalFileName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = $"upload.{image.Extension}";
        if (safeName.Length > 255) safeName = safeName[..255];
        var asset = new MediaAsset(id, userId, purpose, MediaStorageProvider.Local, storageKey,
            safeName, image.MimeType, image.Extension, total, image.Width, image.Height,
            Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), now);
        buffered.Position = 0;
        await storage.SaveAsync(storageKey, buffered, ct);
        try
        {
            await unitOfWork.ExecuteAsync(_ =>
            {
                query.Add(asset);
                return Task.CompletedTask;
            }, ct);
        }
        catch
        {
            await storage.DeleteAsync(storageKey, CancellationToken.None);
            throw;
        }
        return Map(asset);
    }

    public async Task<MediaAssetResponse> GetOwnedAsync(Guid userId, Guid id, CancellationToken ct) =>
        Map(await query.FindOwnedAsync(id, userId, ct) ?? throw new NotFoundException("Media asset was not found."));

    public async Task<MediaContent> GetContentAsync(Guid id, CancellationToken ct)
    {
        var asset = await query.FindActiveAsync(id, ct) ?? throw new NotFoundException("Media asset was not found.");
        if (!await storage.ExistsAsync(asset.StorageKey, ct))
            throw new NotFoundException("Media asset content was not found.");
        return new(await storage.OpenReadAsync(asset.StorageKey, ct), asset.MimeType, asset.SizeBytes);
    }

    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var asset = await query.FindOwnedAsync(id, userId, ct) ?? throw new NotFoundException("Media asset was not found.");
        if (asset.Status == MediaAssetStatus.Deleted) return;
        if (await query.IsReferencedAsync(id, ct))
            throw new ConflictException("The media asset is currently referenced and cannot be deleted.");
        await unitOfWork.ExecuteAsync(async token =>
        {
            await storage.DeleteAsync(asset.StorageKey, token);
            asset.Delete(DateTimeOffset.UtcNow);
        }, ct);
    }

    private static MediaAssetResponse Map(MediaAsset asset) =>
        new(asset.Id, asset.Purpose, asset.MimeType, asset.SizeBytes, asset.Width, asset.Height,
            asset.Status, asset.CreatedAt, $"/api/v1/media-assets/{asset.Id}/content");

    private static ValidationException Field(string key, string value) =>
        new("Media upload is invalid.", new Dictionary<string, string[]> { [key] = [value] });
}
