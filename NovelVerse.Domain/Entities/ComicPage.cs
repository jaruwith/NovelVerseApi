namespace NovelVerse.Domain.Entities;

public sealed class ComicPage
{
    private ComicPage() { }

    public ComicPage(Guid id, Guid episodeId, int sortOrder, Guid mediaAssetId, DateTimeOffset now)
    {
        if (sortOrder < 1) throw new ArgumentOutOfRangeException(nameof(sortOrder));
        if (mediaAssetId == Guid.Empty) throw new ArgumentException("MediaAssetId is required.", nameof(mediaAssetId));
        Id = id;
        EpisodeId = episodeId;
        SortOrder = sortOrder;
        MediaAssetId = mediaAssetId;
        CreatedAt = UpdatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid EpisodeId { get; private set; }
    public Episode Episode { get; private set; } = null!;
    public int SortOrder { get; private set; }
    public Guid MediaAssetId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
