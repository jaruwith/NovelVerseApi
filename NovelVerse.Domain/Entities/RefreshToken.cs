namespace NovelVerse.Domain.Entities;

public sealed class RefreshToken
{
    private RefreshToken() { TokenHash = string.Empty; }

    public RefreshToken(Guid id, Guid userId, string tokenHash, DateTimeOffset expiresAt, DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? ReplacedByTokenId { get; private set; }
    public bool IsUsable(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
    public void Revoke(DateTimeOffset revokedAt, Guid? replacementId = null)
    {
        if (RevokedAt is not null) return;
        RevokedAt = revokedAt;
        ReplacedByTokenId = replacementId;
    }
}
