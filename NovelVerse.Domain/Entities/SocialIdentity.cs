using NovelVerse.Domain.Enums;

namespace NovelVerse.Domain.Entities;

public sealed class SocialIdentity
{
    private SocialIdentity() { ProviderSubject = ProviderEmail = string.Empty; }

    public SocialIdentity(Guid id, Guid userId, SocialProvider provider, string providerSubject,
        string providerEmail, bool emailVerified, DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        Provider = provider;
        ProviderSubject = providerSubject;
        ProviderEmail = providerEmail;
        EmailVerified = emailVerified;
        CreatedAt = createdAt;
        LastLoginAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public SocialProvider Provider { get; private set; }
    public string ProviderSubject { get; private set; }
    public string ProviderEmail { get; private set; }
    public bool EmailVerified { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastLoginAt { get; private set; }

    public void RecordLogin(DateTimeOffset at) => LastLoginAt = at;
}
