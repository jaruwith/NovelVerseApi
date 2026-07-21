namespace NovelVerse.Domain.Entities;

public sealed class UserProfile
{
    private UserProfile() { DisplayName = string.Empty; }

    public UserProfile(Guid id, Guid userId, string displayName, DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        DisplayName = displayName;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string DisplayName { get; private set; }
    public string? CreatorSlug { get; private set; }
    public string? Bio { get; private set; }
    public Guid? AvatarMediaAssetId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void UpdateCreatorProfile(string displayName, string creatorSlug, DateTimeOffset updatedAt)
    {
        DisplayName = displayName;
        CreatorSlug = creatorSlug;
        UpdatedAt = updatedAt;
    }
}
