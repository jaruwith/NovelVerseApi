namespace NovelVerse.Domain.Entities;

public sealed class StoryLike
{
    private StoryLike() { }
    public StoryLike(Guid id, Guid userId, Guid storyId, DateTimeOffset now)
    { Id = id; UserId = userId; StoryId = storyId; CreatedAt = UpdatedAt = now; }
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid StoryId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
