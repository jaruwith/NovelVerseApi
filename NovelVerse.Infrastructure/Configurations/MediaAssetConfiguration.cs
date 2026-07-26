using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class MediaAssetConfiguration : IEntityTypeConfiguration<MediaAsset>
{
    public void Configure(EntityTypeBuilder<MediaAsset> b)
    {
        b.ToTable("media_assets");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.OwnerUserId).HasColumnName("owner_user_id");
        b.HasOne(x => x.OwnerUser).WithMany().HasForeignKey(x => x.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Purpose).HasColumnName("purpose").HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.StorageProvider).HasColumnName("storage_provider").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.StorageKey).HasColumnName("storage_key").HasMaxLength(500);
        b.Property(x => x.OriginalFileName).HasColumnName("original_file_name").HasMaxLength(255);
        b.Property(x => x.MimeType).HasColumnName("mime_type").HasMaxLength(100);
        b.Property(x => x.FileExtension).HasColumnName("file_extension").HasMaxLength(10);
        b.Property(x => x.SizeBytes).HasColumnName("size_bytes");
        b.Property(x => x.Width).HasColumnName("width");
        b.Property(x => x.Height).HasColumnName("height");
        b.Property(x => x.Sha256Hash).HasColumnName("sha256_hash").HasMaxLength(64);
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.Property(x => x.DeletedAt).HasColumnName("deleted_at").HasColumnType("timestamptz");
        b.HasIndex(x => x.OwnerUserId);
        b.HasIndex(x => x.StorageKey).IsUnique();
        b.HasIndex(x => new { x.OwnerUserId, x.Sha256Hash });
        b.HasIndex(x => new { x.OwnerUserId, x.Status });
    }
}
