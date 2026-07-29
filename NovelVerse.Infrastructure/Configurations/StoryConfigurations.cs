using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class StoryConfiguration : IEntityTypeConfiguration<Story>
{
    public void Configure(EntityTypeBuilder<Story> b)
    {
        b.ToTable("stories");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.CreatorUserId).HasColumnName("creator_user_id");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatorUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        b.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(200).IsRequired();
        b.HasIndex(x => x.Slug).IsUnique().HasFilter("deleted_at IS NULL");
        b.Property(x => x.Synopsis).HasColumnName("synopsis").HasMaxLength(5000);
        b.Property(x => x.LanguageCode).HasColumnName("language_code").HasMaxLength(10);
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Visibility).HasColumnName("visibility").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ContentRating).HasColumnName("content_rating").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.StoryType).HasColumnName("story_type").HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(NovelVerse.Domain.Enums.StoryType.Novel);
        b.Property(x => x.ReadingMode).HasColumnName("reading_mode").HasConversion<string>().HasMaxLength(30)
            .HasDefaultValue(NovelVerse.Domain.Enums.ReadingMode.Vertical);
        b.Property(x => x.CoverMediaAssetId).HasColumnName("cover_media_asset_id");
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
        b.HasIndex(x => new { x.CreatorUserId, x.Status });
        b.HasIndex(x => new { x.Status, x.Visibility, x.PublishedAt });
        b.HasIndex(x => new { x.Status, x.Visibility, x.ModerationVisibility, x.PublishedAt });
    }
}

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    private static readonly DateTimeOffset SeedDate = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.ToTable("categories");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Code).HasColumnName("code").HasMaxLength(50);
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(100);
        b.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(80);
        b.HasIndex(x => x.Slug).IsUnique();
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.SortOrder).HasColumnName("sort_order");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        var seeds = new[] { ("fantasy", "แฟนตาซี"), ("romance", "โรแมนซ์"), ("action", "แอ็กชัน"), ("mystery", "ลึกลับ"), ("horror", "สยองขวัญ"), ("science-fiction", "ไซไฟ"), ("drama", "ดราม่า"), ("comedy", "ตลก"), ("slice-of-life", "ชีวิตประจำวัน"), ("other", "อื่น ๆ") };
        b.HasData(seeds.Select((x, i) => new Category(Guid.Parse($"20000000-0000-0000-0000-{i + 1:000000000000}"), x.Item1, x.Item2, x.Item1, true, i + 1, SeedDate)));
    }
}
public sealed class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> b)
    {
        b.ToTable("tags");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(50);
        b.Property(x => x.NormalizedName).HasColumnName("normalized_name").HasMaxLength(50);
        b.HasIndex(x => x.NormalizedName).IsUnique();
        b.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(80);
        b.HasIndex(x => x.Slug).IsUnique();
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
public sealed class StoryCategoryConfiguration : IEntityTypeConfiguration<StoryCategory>
{
    public void Configure(EntityTypeBuilder<StoryCategory> b)
    {
        b.ToTable("story_categories");
        b.HasKey(x => new { x.StoryId, x.CategoryId });
        b.Property(x => x.StoryId).HasColumnName("story_id");
        b.Property(x => x.CategoryId).HasColumnName("category_id");
        b.HasOne(x => x.Story).WithMany(x => x.StoryCategories)
            .HasForeignKey(x => x.StoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Category).WithMany()
            .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.CategoryId);
    }
}
public sealed class StoryTagConfiguration : IEntityTypeConfiguration<StoryTag>
{
    public void Configure(EntityTypeBuilder<StoryTag> b)
    {
        b.ToTable("story_tags");
        b.HasKey(x => new { x.StoryId, x.TagId });
        b.Property(x => x.StoryId).HasColumnName("story_id");
        b.Property(x => x.TagId).HasColumnName("tag_id");
        b.HasOne(x => x.Story).WithMany(x => x.StoryTags)
            .HasForeignKey(x => x.StoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Tag).WithMany()
            .HasForeignKey(x => x.TagId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.TagId);
    }
}
