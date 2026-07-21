namespace NovelVerse.Domain.Entities;

public sealed class Category
{
    private Category() { Code = Name = Slug = string.Empty; }
    public Category(Guid id, string code, string name, string slug, bool isActive, int sortOrder, DateTimeOffset now)
    { Id = id; Code = code; Name = name; Slug = slug; IsActive = isActive; SortOrder = sortOrder; CreatedAt = UpdatedAt = now; }
    public Guid Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public string Slug { get; private set; }
    public bool IsActive { get; private set; }
    public int SortOrder { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
