using Microsoft.EntityFrameworkCore;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class NovelVerseDbContext(DbContextOptions<NovelVerseDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<SocialIdentity> SocialIdentities => Set<SocialIdentity>();
    public DbSet<LegalDocument> LegalDocuments => Set<LegalDocument>();
    public DbSet<UserLegalAcceptance> UserLegalAcceptances => Set<UserLegalAcceptance>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NovelVerseDbContext).Assembly);
}
