using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class EpisodeContentBlockConfiguration : IEntityTypeConfiguration<EpisodeContentBlock>
{
    public void Configure(EntityTypeBuilder<EpisodeContentBlock> b)
    {
        b.ToTable("episode_content_blocks");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.EpisodeId).HasColumnName("episode_id");
        b.HasOne(x => x.Episode).WithMany(x => x.ContentBlocks)
            .HasForeignKey(x => x.EpisodeId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.BlockType).HasColumnName("block_type").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.SortOrder).HasColumnName("sort_order");
        b.Property(x => x.TextContent).HasColumnName("text_content").HasMaxLength(20_000);
        b.Property(x => x.MediaAssetId).HasColumnName("media_asset_id");
        b.HasOne<MediaAsset>().WithMany().HasForeignKey(x => x.MediaAssetId)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.MediaAssetId);
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.HasIndex(x => x.EpisodeId);
        b.HasIndex(x => new { x.EpisodeId, x.SortOrder }).IsUnique();
    }
}
