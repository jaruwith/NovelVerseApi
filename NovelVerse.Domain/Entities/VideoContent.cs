using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class VideoContent
{
    private VideoContent() { VideoId = OriginalUrl = ThumbnailUrl = string.Empty; }

    public VideoContent(Guid id, Guid episodeId, VideoProvider provider, string videoId,
        string originalUrl, string? title, string thumbnailUrl, int? durationSeconds,
        DateTimeOffset now)
    {
        if (episodeId == Guid.Empty) throw new ArgumentException("EpisodeId is required.", nameof(episodeId));
        if (string.IsNullOrWhiteSpace(videoId)) throw new ArgumentException("VideoId is required.", nameof(videoId));
        Id = id; EpisodeId = episodeId; Provider = provider; VideoId = videoId;
        OriginalUrl = originalUrl; Title = title; ThumbnailUrl = thumbnailUrl;
        DurationSeconds = durationSeconds; CreatedAt = UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid EpisodeId { get; private set; }
    public Episode Episode { get; private set; } = null!;
    public VideoProvider Provider { get; private set; }
    public string VideoId { get; private set; }
    public string OriginalUrl { get; private set; }
    public string? Title { get; private set; }
    public string ThumbnailUrl { get; private set; }
    public int? DurationSeconds { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
