namespace NovelVerse.Domain.Entities;

public sealed class Tag
{
    private Tag() { Name = NormalizedName = Slug = string.Empty; }
    public Tag(Guid id, string name, string normalizedName, string slug, DateTimeOffset createdAt)
    { Id = id; Name = name; NormalizedName = normalizedName; Slug = slug; CreatedAt = createdAt; }
    public Guid Id { get; private set; }
    public string Name { get; private set; }
    public string NormalizedName { get; private set; }
    public string Slug { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
