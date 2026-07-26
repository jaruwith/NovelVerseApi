using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class MediaAsset
{
    private MediaAsset()
    {
        StorageKey = OriginalFileName = MimeType = FileExtension = Sha256Hash = string.Empty;
    }

    public MediaAsset(Guid id, Guid ownerUserId, MediaAssetPurpose purpose,
        MediaStorageProvider storageProvider, string storageKey, string originalFileName,
        string mimeType, string fileExtension, long sizeBytes, int width, int height,
        string sha256Hash, DateTimeOffset now)
    {
        if (sizeBytes <= 0 || width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(sizeBytes));
        Id = id;
        OwnerUserId = ownerUserId;
        Purpose = purpose;
        StorageProvider = storageProvider;
        StorageKey = storageKey;
        OriginalFileName = originalFileName;
        MimeType = mimeType;
        FileExtension = fileExtension;
        SizeBytes = sizeBytes;
        Width = width;
        Height = height;
        Sha256Hash = sha256Hash;
        Status = MediaAssetStatus.Active;
        CreatedAt = UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid OwnerUserId { get; private set; }
    public User OwnerUser { get; private set; } = null!;
    public MediaAssetPurpose Purpose { get; private set; }
    public MediaStorageProvider StorageProvider { get; private set; }
    public string StorageKey { get; private set; }
    public string OriginalFileName { get; private set; }
    public string MimeType { get; private set; }
    public string FileExtension { get; private set; }
    public long SizeBytes { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public string Sha256Hash { get; private set; }
    public MediaAssetStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    public void Delete(DateTimeOffset now)
    {
        if (Status == MediaAssetStatus.Deleted) return;
        Status = MediaAssetStatus.Deleted;
        DeletedAt = now;
        UpdatedAt = now;
    }
}
