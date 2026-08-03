using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class CommunityThreadConfiguration : IEntityTypeConfiguration<CommunityThread>
{
    public void Configure(EntityTypeBuilder<CommunityThread> builder)
    {
        builder.ToTable("community_threads", table =>
            table.HasCheckConstraint(
                "ck_community_threads_exactly_one_target",
                "num_nonnulls(story_id, episode_id) = 1"));
        builder.HasKey(thread => thread.Id);
        builder.Property(thread => thread.Id).HasColumnName("id");
        builder.Property(thread => thread.StoryId).HasColumnName("story_id");
        builder.Property(thread => thread.EpisodeId).HasColumnName("episode_id");
        builder.Property(thread => thread.CreatedAt)
            .HasColumnName("created_at").HasColumnType("timestamptz");

        builder.HasOne(thread => thread.Story).WithMany()
            .HasForeignKey(thread => thread.StoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(thread => thread.Episode).WithMany()
            .HasForeignKey(thread => thread.EpisodeId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(thread => thread.StoryId)
            .IsUnique()
            .HasDatabaseName("ux_community_threads_story_id")
            .HasFilter("story_id IS NOT NULL");
        builder.HasIndex(thread => thread.EpisodeId)
            .IsUnique()
            .HasDatabaseName("ux_community_threads_episode_id")
            .HasFilter("episode_id IS NOT NULL");
    }
}

public sealed class CommentConfiguration : IEntityTypeConfiguration<Comment>
{
    public void Configure(EntityTypeBuilder<Comment> builder)
    {
        builder.ToTable("comments", table =>
        {
            table.HasTrigger("trg_comments_one_level_reply");
            table.HasCheckConstraint(
                "ck_comments_parent_not_self",
                "parent_comment_id IS NULL OR parent_comment_id <> id");
            table.HasCheckConstraint("ck_comments_version_nonnegative", "version >= 0");
            table.HasCheckConstraint(
                "ck_comments_timestamp_order",
                "updated_at >= created_at AND " +
                "(edited_at IS NULL OR edited_at >= created_at) AND " +
                "(deleted_at IS NULL OR deleted_at >= created_at) AND " +
                "(moderation_updated_at IS NULL OR moderation_updated_at >= created_at)");
            table.HasCheckConstraint(
                "ck_comments_state",
                "(deletion_kind = 'None' AND author_user_id IS NOT NULL " +
                "AND body IS NOT NULL AND length(btrim(body)) > 0 AND deleted_at IS NULL) OR " +
                "(deletion_kind = 'Author' AND author_user_id IS NOT NULL " +
                "AND body IS NULL AND is_spoiler = FALSE AND deleted_at IS NOT NULL) OR " +
                "(deletion_kind = 'Account' AND author_user_id IS NULL " +
                "AND body IS NULL AND is_spoiler = FALSE AND deleted_at IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_comments_idempotency_hash_lengths",
                "octet_length(creation_idempotency_key_hash) = 32 " +
                "AND octet_length(creation_request_hash) = 32");
        });

        builder.HasKey(comment => comment.Id);
        builder.Property(comment => comment.Id).HasColumnName("id");
        builder.Property(comment => comment.ThreadId).HasColumnName("thread_id");
        builder.Property(comment => comment.ParentCommentId).HasColumnName("parent_comment_id");
        builder.Property(comment => comment.AuthorUserId).HasColumnName("author_user_id");
        builder.Property(comment => comment.Body).HasColumnName("body").HasMaxLength(4_000);
        builder.Property(comment => comment.IsSpoiler).HasColumnName("is_spoiler");
        builder.Property(comment => comment.DeletionKind).HasColumnName("deletion_kind")
            .HasConversion<string>().HasMaxLength(20);
        builder.Property(comment => comment.ModerationVisibility)
            .HasColumnName("moderation_visibility")
            .HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(ModerationVisibility.Visible);
        builder.Property(comment => comment.CreatedAt)
            .HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(comment => comment.UpdatedAt)
            .HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(comment => comment.EditedAt)
            .HasColumnName("edited_at").HasColumnType("timestamptz");
        builder.Property(comment => comment.DeletedAt)
            .HasColumnName("deleted_at").HasColumnType("timestamptz");
        builder.Property(comment => comment.ModerationUpdatedAt)
            .HasColumnName("moderation_updated_at").HasColumnType("timestamptz");
        builder.Property(comment => comment.ModeratedByUserId)
            .HasColumnName("moderated_by_user_id");
        builder.Property(comment => comment.Version).HasColumnName("version")
            .IsConcurrencyToken();
        builder.Property(comment => comment.CreationIdempotencyKeyHash)
            .HasColumnName("creation_idempotency_key_hash").HasColumnType("bytea");
        builder.Property(comment => comment.CreationRequestHash)
            .HasColumnName("creation_request_hash").HasColumnType("bytea");

        builder.HasOne(comment => comment.Thread).WithMany()
            .HasForeignKey(comment => comment.ThreadId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(comment => comment.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(comment => comment.ModeratedByUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasAlternateKey(comment => new { comment.Id, comment.ThreadId })
            .HasName("ak_comments_id_thread_id");
        builder.HasOne(comment => comment.ParentComment)
            .WithMany(comment => comment.Replies)
            .HasForeignKey(comment => new { comment.ParentCommentId, comment.ThreadId })
            .HasPrincipalKey(comment => new { comment.Id, comment.ThreadId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(comment => new
            {
                comment.AuthorUserId,
                comment.CreationIdempotencyKeyHash
            })
            .IsUnique()
            .HasDatabaseName("ux_comments_author_idempotency")
            .HasFilter("author_user_id IS NOT NULL");
        builder.HasIndex(comment => new
            {
                comment.ParentCommentId,
                comment.ThreadId,
                comment.CreatedAt,
                comment.Id
            })
            .HasDatabaseName("ix_comments_parent_thread_created_id");
        builder.HasIndex(comment => new
            {
                comment.ThreadId,
                comment.CreatedAt,
                comment.Id
            })
            .HasDatabaseName("ix_comments_visible_roots_thread_created_id")
            .HasFilter("parent_comment_id IS NULL AND moderation_visibility = 'Visible'");
        builder.HasIndex(comment => new { comment.AuthorUserId, comment.Id })
            .HasDatabaseName("ix_comments_author_id");
        builder.HasIndex(comment => new
            {
                comment.AuthorUserId,
                comment.ThreadId,
                comment.ParentCommentId,
                comment.CreatedAt
            })
            .HasDatabaseName("ix_comments_recent_duplicate");
    }
}

public sealed class CommentLikeConfiguration : IEntityTypeConfiguration<CommentLike>
{
    public void Configure(EntityTypeBuilder<CommentLike> builder)
    {
        builder.ToTable("comment_likes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.UserId).HasColumnName("user_id");
        builder.Property(x => x.CommentId).HasColumnName("comment_id");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(x => new { x.UserId, x.CommentId }).IsUnique();
        builder.HasIndex(x => x.CommentId);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Comment>().WithMany().HasForeignKey(x => x.CommentId).OnDelete(DeleteBehavior.Restrict);
    }
}
