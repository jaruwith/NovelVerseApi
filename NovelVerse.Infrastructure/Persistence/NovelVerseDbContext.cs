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
    public DbSet<Story> Stories => Set<Story>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<StoryCategory> StoryCategories => Set<StoryCategory>();
    public DbSet<StoryTag> StoryTags => Set<StoryTag>();
    public DbSet<Episode> Episodes => Set<Episode>();
    public DbSet<EpisodeContentBlock> EpisodeContentBlocks => Set<EpisodeContentBlock>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<ComicPage> ComicPages => Set<ComicPage>();
    public DbSet<VideoContent> VideoContents => Set<VideoContent>();
    public DbSet<StoryBookmark> StoryBookmarks => Set<StoryBookmark>();
    public DbSet<ReadingProgress> ReadingProgress => Set<ReadingProgress>();
    public DbSet<ModerationReport> ModerationReports => Set<ModerationReport>();
    public DbSet<ModerationAudit> ModerationAudits => Set<ModerationAudit>();
    public DbSet<EngagementSession> EngagementSessions => Set<EngagementSession>();
    public DbSet<EngagementActivityFact> EngagementActivityFacts => Set<EngagementActivityFact>();
    public DbSet<EngagementDailyViewer> EngagementDailyViewers => Set<EngagementDailyViewer>();
    public DbSet<StoryEngagementDaily> StoryEngagementDaily => Set<StoryEngagementDaily>();
    public DbSet<EpisodeEngagementDaily> EpisodeEngagementDaily => Set<EpisodeEngagementDaily>();
    public DbSet<StoryLike> StoryLikes => Set<StoryLike>();
    public DbSet<CreatorFollow> CreatorFollows => Set<CreatorFollow>();
    public DbSet<CommunityThread> CommunityThreads => Set<CommunityThread>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<CommentLike> CommentLikes => Set<CommentLike>();
    public DbSet<CommentReportEvidence> CommentReportEvidence => Set<CommentReportEvidence>();
    public DbSet<NotificationOutboxEvent> NotificationOutboxEvents => Set<NotificationOutboxEvent>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NovelVerseDbContext).Assembly);
}
