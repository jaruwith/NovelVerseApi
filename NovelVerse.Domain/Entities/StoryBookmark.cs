namespace NovelVerse.Domain.Entities;

public sealed class StoryBookmark
{
    private StoryBookmark() { }
    public StoryBookmark(Guid id, Guid userId, Guid storyId, DateTimeOffset createdAt)
    {
        Id = id; UserId = userId; StoryId = storyId; CreatedAt = createdAt;
    }
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid StoryId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
