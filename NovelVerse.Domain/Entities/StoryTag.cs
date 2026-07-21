namespace NovelVerse.Domain.Entities;

public sealed class StoryTag
{
    private StoryTag() { }
    public StoryTag(Guid storyId, Guid tagId) { StoryId = storyId; TagId = tagId; }
    public Guid StoryId { get; private set; }
    public Guid TagId { get; private set; }
    public Story Story { get; private set; } = null!; public Tag Tag { get; private set; } = null!;
}
