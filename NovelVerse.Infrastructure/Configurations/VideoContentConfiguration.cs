using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class VideoContentConfiguration : IEntityTypeConfiguration<VideoContent>
{
    public void Configure(EntityTypeBuilder<VideoContent> b)
    {
        b.ToTable("video_contents");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.EpisodeId).HasColumnName("episode_id");
        b.HasOne(x => x.Episode).WithOne(x => x.VideoContent).HasForeignKey<VideoContent>(x => x.EpisodeId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.Provider).HasColumnName("provider").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.VideoId).HasColumnName("video_id").HasMaxLength(100).IsRequired();
        b.Property(x => x.OriginalUrl).HasColumnName("original_url").HasMaxLength(2048).IsRequired();
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200);
        b.Property(x => x.ThumbnailUrl).HasColumnName("thumbnail_url").HasMaxLength(2048).IsRequired();
        b.Property(x => x.DurationSeconds).HasColumnName("duration_seconds");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.HasIndex(x => x.EpisodeId).IsUnique();
        b.HasIndex(x => new { x.Provider, x.VideoId });
    }
}
