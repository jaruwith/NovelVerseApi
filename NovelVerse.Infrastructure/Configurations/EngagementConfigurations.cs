using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class EngagementSessionConfiguration : IEntityTypeConfiguration<EngagementSession>
{
    public void Configure(EntityTypeBuilder<EngagementSession> b)
    {
        b.ToTable("engagement_sessions", t => t.HasCheckConstraint("ck_engagement_session_viewer",
            "(viewer_kind = 'Authenticated' AND user_id IS NOT NULL AND anonymous_viewer_digest IS NULL) OR (viewer_kind = 'Anonymous' AND user_id IS NULL AND anonymous_viewer_digest IS NOT NULL)"));
        b.HasKey(x=>x.Id); b.Property(x=>x.Id).HasColumnName("id");
        b.Property(x=>x.TargetType).HasColumnName("target_type").HasConversion<string>().HasMaxLength(20);
        b.Property(x=>x.StoryId).HasColumnName("story_id"); b.HasOne<Story>().WithMany().HasForeignKey(x=>x.StoryId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x=>x.EpisodeId).HasColumnName("episode_id"); b.HasOne<Episode>().WithMany().HasForeignKey(x=>x.EpisodeId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x=>x.StoryType).HasColumnName("story_type").HasConversion<string>().HasMaxLength(20);
        b.Property(x=>x.ContentRevision).HasColumnName("content_revision").HasMaxLength(64);
        b.Property(x=>x.ViewerKind).HasColumnName("viewer_kind").HasConversion<string>().HasMaxLength(20);
        b.Property(x=>x.UserId).HasColumnName("user_id"); b.HasOne<User>().WithMany().HasForeignKey(x=>x.UserId).OnDelete(DeleteBehavior.SetNull);
        b.Property(x=>x.AnonymousViewerDigest).HasColumnName("anonymous_viewer_digest").HasMaxLength(64);
        b.Property(x=>x.ClientSessionKey).HasColumnName("client_session_key").HasMaxLength(100);
        b.Property(x=>x.StartIdempotencyKey).HasColumnName("start_idempotency_key").HasMaxLength(100);
        b.Property(x=>x.StartRequestHash).HasColumnName("start_request_hash").HasMaxLength(64);
        b.Property(x=>x.StartedAt).HasColumnName("started_at").HasColumnType("timestamptz");
        b.Property(x=>x.LastActivityAt).HasColumnName("last_activity_at").HasColumnType("timestamptz");
        b.Property(x=>x.EndedAt).HasColumnName("ended_at").HasColumnType("timestamptz");
        b.Property(x=>x.AcceptedActiveSeconds).HasColumnName("accepted_active_seconds");
        b.Property(x=>x.HighestAcceptedProgress).HasColumnName("highest_accepted_progress").HasPrecision(5,2);
        b.Property(x=>x.QualifiedAt).HasColumnName("qualified_at").HasColumnType("timestamptz");
        b.Property(x=>x.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamptz");
        b.Property(x=>x.CountedView).HasColumnName("counted_view"); b.Property(x=>x.Version).HasColumnName("version").IsConcurrencyToken();
        b.Property(x=>x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x=>x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.HasIndex(x=>new{x.StoryId,x.EpisodeId,x.LastActivityAt});
        b.HasIndex(x=>new{x.UserId,x.CreatedAt}); b.HasIndex(x=>new{x.AnonymousViewerDigest,x.CreatedAt});
        b.HasIndex(x=>new{x.ClientSessionKey,x.ViewerKind,x.UserId,x.AnonymousViewerDigest}).IsUnique().AreNullsDistinct(false);
        b.HasIndex(x=>new{x.StartIdempotencyKey,x.ViewerKind,x.UserId,x.AnonymousViewerDigest}).IsUnique().AreNullsDistinct(false);
    }
}

public sealed class EngagementActivityFactConfiguration : IEntityTypeConfiguration<EngagementActivityFact>
{
    public void Configure(EntityTypeBuilder<EngagementActivityFact> b)
    {
        b.ToTable("engagement_activity_facts"); b.HasKey(x=>x.Id); b.Property(x=>x.Id).HasColumnName("id");
        b.Property(x=>x.SessionId).HasColumnName("session_id"); b.HasOne<EngagementSession>().WithMany().HasForeignKey(x=>x.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x=>x.Sequence).HasColumnName("sequence"); b.Property(x=>x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100);
        b.Property(x=>x.CanonicalRequestHash).HasColumnName("canonical_request_hash").HasMaxLength(64);
        b.Property(x=>x.ActivityType).HasColumnName("activity_type").HasConversion<string>().HasMaxLength(20);
        b.Property(x=>x.AcceptedActiveSeconds).HasColumnName("accepted_active_seconds");
        b.Property(x=>x.AcceptedProgress).HasColumnName("accepted_progress").HasPrecision(5,2);
        b.Property(x=>x.QualifiedTransition).HasColumnName("qualified_transition"); b.Property(x=>x.CompletionTransition).HasColumnName("completion_transition");
        b.Property(x=>x.ServerAcceptedAt).HasColumnName("server_accepted_at").HasColumnType("timestamptz");
        b.Property(x=>x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.HasIndex(x=>new{x.SessionId,x.Sequence}).IsUnique(); b.HasIndex(x=>new{x.SessionId,x.IdempotencyKey}).IsUnique();
        b.HasIndex(x=>x.CreatedAt);
    }
}

public sealed class EngagementDailyViewerConfiguration : IEntityTypeConfiguration<EngagementDailyViewer>
{
    public void Configure(EntityTypeBuilder<EngagementDailyViewer> b)
    {
        b.ToTable("engagement_daily_viewers", t=>t.HasCheckConstraint("ck_engagement_daily_viewer_identity",
            "(viewer_kind = 'Authenticated' AND user_id IS NOT NULL AND anonymous_viewer_digest IS NULL) OR (viewer_kind = 'Anonymous' AND user_id IS NULL AND anonymous_viewer_digest IS NOT NULL)"));
        b.HasKey(x=>x.Id); b.Property(x=>x.Id).HasColumnName("id"); b.Property(x=>x.Date).HasColumnName("utc_date").HasColumnType("date");
        b.Property(x=>x.TargetType).HasColumnName("target_type").HasConversion<string>().HasMaxLength(20); b.Property(x=>x.StoryId).HasColumnName("story_id");
        b.Property(x=>x.EpisodeId).HasColumnName("episode_id"); b.Property(x=>x.ViewerKind).HasColumnName("viewer_kind").HasConversion<string>().HasMaxLength(20);
        b.Property(x=>x.UserId).HasColumnName("user_id"); b.Property(x=>x.AnonymousViewerDigest).HasColumnName("anonymous_viewer_digest").HasMaxLength(64);
        b.Property(x=>x.FirstViewedAt).HasColumnName("first_viewed_at").HasColumnType("timestamptz"); b.Property(x=>x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.HasIndex(x=>new{x.Date,x.TargetType,x.StoryId,x.EpisodeId,x.ViewerKind,x.UserId,x.AnonymousViewerDigest}).IsUnique().AreNullsDistinct(false);
        b.HasIndex(x=>new{x.UserId,x.CreatedAt}); b.HasIndex(x=>new{x.AnonymousViewerDigest,x.CreatedAt});
    }
}

public sealed class StoryEngagementDailyConfiguration : IEntityTypeConfiguration<StoryEngagementDaily>
{
    public void Configure(EntityTypeBuilder<StoryEngagementDaily> b)
    { b.ToTable("story_engagement_daily"); b.HasKey(x=>new{x.Date,x.StoryId}); b.Property(x=>x.Date).HasColumnName("utc_date").HasColumnType("date");
      b.Property(x=>x.StoryId).HasColumnName("story_id"); b.HasOne<Story>().WithMany().HasForeignKey(x=>x.StoryId).OnDelete(DeleteBehavior.Restrict);
      Map(b); b.HasIndex(x=>new{x.StoryId,x.Date}); }
    private static void Map(EntityTypeBuilder<StoryEngagementDaily>b){b.Property(x=>x.StoryViewCount).HasColumnName("story_view_count");b.Property(x=>x.StoryUniqueViewerCount).HasColumnName("story_unique_viewer_count");b.Property(x=>x.EpisodeSessionStarts).HasColumnName("episode_session_starts");b.Property(x=>x.QualifiedEpisodeViews).HasColumnName("qualified_episode_views");b.Property(x=>x.EpisodeUniqueViewers).HasColumnName("episode_unique_viewers");b.Property(x=>x.AcceptedActiveSeconds).HasColumnName("accepted_active_seconds");b.Property(x=>x.CompletionCount).HasColumnName("completion_count");b.Property(x=>x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");b.Property(x=>x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");}
}
public sealed class EpisodeEngagementDailyConfiguration : IEntityTypeConfiguration<EpisodeEngagementDaily>
{
    public void Configure(EntityTypeBuilder<EpisodeEngagementDaily>b){b.ToTable("episode_engagement_daily");b.HasKey(x=>new{x.Date,x.EpisodeId});b.Property(x=>x.Date).HasColumnName("utc_date").HasColumnType("date");b.Property(x=>x.EpisodeId).HasColumnName("episode_id");b.HasOne<Episode>().WithMany().HasForeignKey(x=>x.EpisodeId).OnDelete(DeleteBehavior.Restrict);b.Property(x=>x.StoryId).HasColumnName("story_id");b.Property(x=>x.SessionStarts).HasColumnName("session_starts");b.Property(x=>x.QualifiedViews).HasColumnName("qualified_views");b.Property(x=>x.UniqueViewers).HasColumnName("unique_viewers");b.Property(x=>x.AcceptedActiveSeconds).HasColumnName("accepted_active_seconds");b.Property(x=>x.CompletionCount).HasColumnName("completion_count");b.Property(x=>x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");b.Property(x=>x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");b.HasIndex(x=>new{x.EpisodeId,x.Date});}
}
