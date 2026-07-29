using NovelVerse.Domain.Enums;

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
    public ModerationVisibility ModerationVisibility { get; private set; } = ModerationVisibility.Visible;
    public DateTimeOffset? ModerationUpdatedAt { get; private set; }
    public Guid? ModeratedByUserId { get; private set; }
    public int ModerationVersion { get; private set; }

    public void UpdateCreatorProfile(string displayName, string creatorSlug, DateTimeOffset updatedAt)
    {
        DisplayName = displayName;
        CreatorSlug = creatorSlug;
        UpdatedAt = updatedAt;
    }

    public void Hide(Guid moderatorId, DateTimeOffset now)
    {
        if (ModerationVisibility == ModerationVisibility.Hidden) throw new NovelVerse.Domain.Exceptions.ModerationStateConflictException("The public profile is already hidden.");
        ModerationVisibility = ModerationVisibility.Hidden; ModeratedByUserId = moderatorId;
        ModerationUpdatedAt = UpdatedAt = now; ModerationVersion++;
    }
    public void Restore(Guid moderatorId, DateTimeOffset now)
    {
        if (ModerationVisibility == ModerationVisibility.Visible) throw new NovelVerse.Domain.Exceptions.ModerationStateConflictException("The public profile is already visible.");
        ModerationVisibility = ModerationVisibility.Visible; ModeratedByUserId = moderatorId;
        ModerationUpdatedAt = UpdatedAt = now; ModerationVersion++;
    }
}
