using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Application.Features.Identity.Interfaces;

public interface IUserQuery
{
    Task<SocialIdentity?> FindIdentityAsync(SocialProvider provider, string providerSubject, CancellationToken cancellationToken);
    Task<User?> FindByVerifiedEmailAsync(string email, CancellationToken cancellationToken);
    Task<User?> FindAsync(Guid userId, CancellationToken cancellationToken);
    Task<UserProfile?> FindProfileAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> CreatorSlugExistsAsync(string creatorSlug, Guid exceptUserId, CancellationToken cancellationToken);
    Task<bool> HasPublishedStoryAsync(Guid userId, CancellationToken cancellationToken);
    void Add(User user);
    void Add(UserProfile profile);
    void Add(SocialIdentity identity);
}
