namespace NovelVerse.Domain.Entities;

public sealed class StoryCategory
{
    private StoryCategory() { }
    public StoryCategory(Guid storyId, Guid categoryId) { StoryId = storyId; CategoryId = categoryId; }
    public Guid StoryId { get; private set; }
    public Guid CategoryId { get; private set; }
    public Story Story { get; private set; } = null!; public Category Category { get; private set; } = null!;
}
