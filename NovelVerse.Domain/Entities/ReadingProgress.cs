namespace NovelVerse.Domain.Entities;

public sealed class ReadingProgress
{
    private ReadingProgress() { }
    public ReadingProgress(Guid id, Guid userId, Guid storyId, Guid episodeId, DateTimeOffset now)
    {
        Id = id; UserId = userId; StoryId = storyId; EpisodeId = episodeId;
        CreatedAt = UpdatedAt = LastAccessedAt = now;
    }
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid StoryId { get; private set; }
    public Guid EpisodeId { get; private set; }
    public DateTimeOffset LastAccessedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public void Access(Guid episodeId, DateTimeOffset now)
    {
        EpisodeId = episodeId; LastAccessedAt = UpdatedAt = now;
    }
}
