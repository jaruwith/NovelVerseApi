namespace NovelVerse.Application.Features.Media;

public sealed class MediaStorageOptions
{
    public const string SectionName = "MediaStorage";
    public string Provider { get; init; } = "LOCAL";
    public string LocalRoot { get; init; } = "App_Data/media";
    public long MaxFileSizeBytes { get; init; } = 10 * 1024 * 1024;
    public int MaxWidth { get; init; } = 12_000;
    public int MaxHeight { get; init; } = 12_000;
    public string[] AllowedMimeTypes { get; init; } = ["image/jpeg", "image/png", "image/webp"];
}
