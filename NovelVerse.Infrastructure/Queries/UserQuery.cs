using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Queries;

public sealed class UserQuery(NovelVerseDbContext dbContext) : IUserQuery
{
    public Task<SocialIdentity?> FindIdentityAsync(SocialProvider provider, string providerSubject, CancellationToken ct) =>
        dbContext.SocialIdentities.SingleOrDefaultAsync(x => x.Provider == provider && x.ProviderSubject == providerSubject, ct);
    public async Task<User?> FindByVerifiedEmailAsync(string email, CancellationToken ct)
    {
        var userId = await dbContext.SocialIdentities.Where(x => x.EmailVerified && x.ProviderEmail == email)
            .Select(x => (Guid?)x.UserId).FirstOrDefaultAsync(ct);
        return userId is null ? null : await dbContext.Users.FindAsync([userId.Value], ct);
    }
    public Task<User?> FindAsync(Guid userId, CancellationToken ct) => dbContext.Users.SingleOrDefaultAsync(x => x.Id == userId, ct);
    public Task<UserProfile?> FindProfileAsync(Guid userId, CancellationToken ct) => dbContext.UserProfiles.SingleOrDefaultAsync(x => x.UserId == userId, ct);
    public Task<bool> CreatorSlugExistsAsync(string creatorSlug, Guid exceptUserId, CancellationToken ct) =>
        dbContext.UserProfiles.AsNoTracking().AnyAsync(
            profile => profile.CreatorSlug == creatorSlug && profile.UserId != exceptUserId,
            ct);
    public Task<bool> HasPublishedStoryAsync(Guid userId, CancellationToken ct) =>
        dbContext.Stories.AsNoTracking().AnyAsync(
            story => story.CreatorUserId == userId &&
                     story.PublishedAt != null,
            ct);
    public void Add(User user) => dbContext.Users.Add(user);
    public void Add(UserProfile profile) => dbContext.UserProfiles.Add(profile);
    public void Add(SocialIdentity identity) => dbContext.SocialIdentities.Add(identity);
}
