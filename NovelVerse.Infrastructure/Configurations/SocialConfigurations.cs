using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class StoryLikeConfiguration : IEntityTypeConfiguration<StoryLike>
{
    public void Configure(EntityTypeBuilder<StoryLike> b)
    {
        b.ToTable("story_likes"); b.HasKey(x => x.Id);
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.HasIndex(x => new { x.UserId, x.StoryId }).IsUnique();
        b.HasIndex(x => x.StoryId);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Story>().WithMany().HasForeignKey(x => x.StoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CreatorFollowConfiguration : IEntityTypeConfiguration<CreatorFollow>
{
    public void Configure(EntityTypeBuilder<CreatorFollow> b)
    {
        b.ToTable("creator_follows"); b.HasKey(x => x.Id);
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.HasIndex(x => new { x.FollowerUserId, x.CreatorProfileId }).IsUnique();
        b.HasIndex(x => x.CreatorProfileId); b.HasIndex(x => x.FollowerUserId);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.FollowerUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserProfile>().WithMany().HasForeignKey(x => x.CreatorProfileId).OnDelete(DeleteBehavior.Restrict);
    }
}
