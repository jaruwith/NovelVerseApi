using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class ComicPageConfiguration : IEntityTypeConfiguration<ComicPage>
{
    public void Configure(EntityTypeBuilder<ComicPage> b)
    {
        b.ToTable("comic_pages");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.EpisodeId).HasColumnName("episode_id");
        b.HasOne(x => x.Episode).WithMany(x => x.ComicPages)
            .HasForeignKey(x => x.EpisodeId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.SortOrder).HasColumnName("sort_order");
        b.Property(x => x.MediaAssetId).HasColumnName("media_asset_id");
        b.HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.MediaAssetId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.HasIndex(x => new { x.EpisodeId, x.SortOrder }).IsUnique();
        b.HasIndex(x => x.MediaAssetId);
    }
}
