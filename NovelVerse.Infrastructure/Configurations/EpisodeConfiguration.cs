using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class EpisodeConfiguration : IEntityTypeConfiguration<Episode>
{
    public void Configure(EntityTypeBuilder<Episode> b)
    {
        b.ToTable("episodes");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.StoryId).HasColumnName("story_id");
        b.HasOne(x => x.Story).WithMany(x => x.Episodes).HasForeignKey(x => x.StoryId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        b.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(200).IsRequired();
        b.Property(x => x.EpisodeNumber).HasColumnName("episode_number");
        b.Property(x => x.SortOrder).HasColumnName("sort_order");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Visibility).HasColumnName("visibility").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Synopsis).HasColumnName("synopsis").HasMaxLength(2000);
        b.Property(x => x.PublishedAt).HasColumnName("published_at").HasColumnType("timestamptz");
        b.Property(x => x.ArchivedAt).HasColumnName("archived_at").HasColumnType("timestamptz");
        b.Property(x => x.DeletedAt).HasColumnName("deleted_at").HasColumnType("timestamptz");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.Property(x => x.ModerationVisibility).HasColumnName("moderation_visibility").HasConversion<string>()
            .HasMaxLength(20).HasDefaultValue(NovelVerse.Domain.Enums.ModerationVisibility.Visible);
        b.Property(x => x.ModerationUpdatedAt).HasColumnName("moderation_updated_at").HasColumnType("timestamptz");
        b.Property(x => x.ModeratedByUserId).HasColumnName("moderated_by_user_id");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ModeratedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.ModerationVersion).HasColumnName("moderation_version").IsConcurrencyToken();
        b.Property(x => x.WordCount).HasColumnName("word_count").HasDefaultValue(0);
        b.HasIndex(x => new { x.StoryId, x.Slug }).IsUnique().HasFilter("deleted_at IS NULL");
        b.HasIndex(x => new { x.StoryId, x.EpisodeNumber }).IsUnique().HasFilter("deleted_at IS NULL");
        b.HasIndex(x => x.StoryId);
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.Visibility);
        b.HasIndex(x => x.SortOrder);
        b.HasIndex(x => x.PublishedAt);
        b.HasIndex(x => new { x.StoryId, x.Status, x.Visibility, x.SortOrder });
        b.HasIndex(x => new { x.StoryId, x.Status, x.Visibility, x.ModerationVisibility, x.PublishedAt });
        b.HasIndex(x => new { x.StoryId, x.SortOrder, x.EpisodeNumber, x.Id })
            .HasDatabaseName("IX_episodes_reader_navigation_adjacency")
            .IncludeProperties(x => new { x.Title, x.Slug })
            .HasFilter(
                "deleted_at IS NULL AND status = 'Published' AND visibility = 'Public' " +
                "AND moderation_visibility = 'Visible'");
    }
}
