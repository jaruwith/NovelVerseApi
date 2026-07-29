using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class User
{
    private User() { }

    public User(Guid id, DateTimeOffset createdAt)
    {
        Id = id;
        Status = UserStatus.PendingLegalAcceptance;
        Role = UserRole.User;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public UserStatus Status { get; private set; }
    public UserRole Role { get; private set; }
    public DateTimeOffset? ActivatedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    public void Activate(DateTimeOffset activatedAt)
    {
        if (Status != UserStatus.PendingLegalAcceptance) return;
        Status = UserStatus.Active;
        ActivatedAt = activatedAt;
        UpdatedAt = activatedAt;
    }

    public void SetRole(UserRole role, DateTimeOffset now) { Role = role; UpdatedAt = now; }
}
