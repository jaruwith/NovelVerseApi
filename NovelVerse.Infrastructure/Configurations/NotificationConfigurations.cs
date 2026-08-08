using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;
using NovelVerse.Infrastructure.Notifications;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class NotificationOutboxEventConfiguration : IEntityTypeConfiguration<NotificationOutboxEvent>
{
    public void Configure(EntityTypeBuilder<NotificationOutboxEvent> builder)
    {
        builder.ToTable("notification_outbox_events", table =>
        {
            table.HasCheckConstraint("ck_notification_outbox_schema_version", "schema_version = 1");
            table.HasCheckConstraint("ck_notification_outbox_event_type",
                "event_type IN ('COMMENT_REPLY_CREATED','COMMENT_LIKE_CREATED','CREATOR_CONTENT_COMMENT_CREATED','CREATOR_FOLLOW_CREATED','MODERATION_REPORT_RESOLVED','MODERATION_VISIBILITY_CHANGED')");
            table.HasCheckConstraint("ck_notification_outbox_target_type",
                "target_type IN ('COMMENT','STORY','EPISODE','CREATOR_PROFILE','USER_PROFILE','MODERATION_REPORT')");
            table.HasCheckConstraint("ck_notification_outbox_source_type",
                "source_aggregate_type IN ('COMMENT','COMMENT_LIKE','CREATOR_FOLLOW','MODERATION_REPORT','MODERATION_OPERATION')");
            table.HasCheckConstraint("ck_notification_outbox_hash_length", "octet_length(deduplication_key) = 32");
            table.HasCheckConstraint("ck_notification_outbox_payload",
                "jsonb_typeof(payload) = 'object' AND octet_length(payload::text) <= 4096");
            table.HasCheckConstraint("ck_notification_outbox_versions_attempts",
                "source_aggregate_version > 0 AND attempt_count >= 0 AND attempt_count <= 8");
            table.HasCheckConstraint("ck_notification_outbox_timestamp_order",
                "available_at >= occurred_at AND " +
                "(locked_until IS NULL OR locked_until >= occurred_at) AND " +
                "(processed_at IS NULL OR processed_at >= occurred_at) AND " +
                "(dead_lettered_at IS NULL OR dead_lettered_at >= occurred_at) AND " +
                "(last_error_at IS NULL OR last_error_at >= occurred_at)");
            table.HasCheckConstraint("ck_notification_outbox_lease_pair",
                "(locked_by IS NULL) = (locked_until IS NULL)");
            table.HasCheckConstraint("ck_notification_outbox_state",
                "(processed_at IS NULL AND dead_lettered_at IS NULL AND processing_outcome IS NULL) OR " +
                "(processed_at IS NOT NULL AND dead_lettered_at IS NULL AND processing_outcome IN ('MATERIALIZED','SUPPRESSED')) OR " +
                "(processed_at IS NULL AND dead_lettered_at IS NOT NULL AND processing_outcome IS NULL)");
            table.HasCheckConstraint("ck_notification_outbox_terminal_unleased",
                "(processed_at IS NULL AND dead_lettered_at IS NULL) OR (locked_by IS NULL AND locked_until IS NULL)");
            table.HasCheckConstraint("ck_notification_outbox_error_pair",
                "(last_error_code IS NULL) = (last_error_at IS NULL)");
            table.HasCheckConstraint("ck_notification_outbox_error_code",
                "last_error_code IS NULL OR last_error_code IN ('TRANSIENT_DATABASE','INVALID_EVENT_TYPE','UNSUPPORTED_SCHEMA','INVALID_PAYLOAD','INTEGRITY_CONFLICT','LEASE_EXPIRED')");
            table.HasCheckConstraint("ck_notification_outbox_actor_snapshot",
                "actor_display_snapshot IS NULL OR (char_length(actor_display_snapshot) <= 100 AND actor_display_snapshot IS NFC NORMALIZED AND actor_display_snapshot !~ '[[:cntrl:]]')");
        });

        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).HasColumnName("id");
        builder.Property(item => item.EventType).HasColumnName("event_type").HasMaxLength(60)
            .HasConversion(value => NotificationWireNames.EventType(value), value => NotificationWireNames.EventType(value));
        builder.Property(item => item.SchemaVersion).HasColumnName("schema_version");
        builder.Property(item => item.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
        builder.Property(item => item.AvailableAt).HasColumnName("available_at").HasColumnType("timestamptz");
        builder.Property(item => item.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(item => item.ActorDisplaySnapshot).HasColumnName("actor_display_snapshot").HasMaxLength(100);
        builder.Property(item => item.RecipientUserId).HasColumnName("recipient_user_id");
        builder.Property(item => item.TargetType).HasColumnName("target_type").HasMaxLength(30)
            .HasConversion(value => NotificationWireNames.TargetType(value), value => NotificationWireNames.TargetType(value));
        builder.Property(item => item.TargetId).HasColumnName("target_id");
        builder.Property(item => item.SourceAggregateType).HasColumnName("source_aggregate_type").HasMaxLength(30)
            .HasConversion(value => NotificationWireNames.SourceAggregateType(value), value => NotificationWireNames.SourceAggregateType(value));
        builder.Property(item => item.SourceAggregateId).HasColumnName("source_aggregate_id");
        builder.Property(item => item.SourceAggregateVersion).HasColumnName("source_aggregate_version");
        builder.Property(item => item.DeduplicationKey).HasColumnName("deduplication_key").HasColumnType("bytea");
        builder.Property(item => item.Payload).HasColumnName("payload").HasColumnType("jsonb");
        builder.Property(item => item.AttemptCount).HasColumnName("attempt_count");
        builder.Property(item => item.LockedBy).HasColumnName("locked_by");
        builder.Property(item => item.LockedUntil).HasColumnName("locked_until").HasColumnType("timestamptz");
        builder.Property(item => item.ProcessedAt).HasColumnName("processed_at").HasColumnType("timestamptz");
        builder.Property(item => item.DeadLetteredAt).HasColumnName("dead_lettered_at").HasColumnType("timestamptz");
        builder.Property(item => item.ProcessingOutcome).HasColumnName("processing_outcome").HasMaxLength(20)
            .HasConversion(
                value => value.HasValue ? NotificationWireNames.ProcessingOutcome(value.Value) : null,
                value => value == null ? null : NotificationWireNames.ProcessingOutcome(value));
        builder.Property(item => item.LastErrorCode).HasColumnName("last_error_code").HasMaxLength(40);
        builder.Property(item => item.LastErrorAt).HasColumnName("last_error_at").HasColumnType("timestamptz");

        builder.HasOne<User>().WithMany().HasForeignKey(item => item.RecipientUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(item => item.ActorUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(item => item.DeduplicationKey).IsUnique()
            .HasDatabaseName("ux_notification_outbox_deduplication_key");
        builder.HasIndex(item => new { item.AvailableAt, item.OccurredAt, item.Id })
            .HasDatabaseName("ix_notification_outbox_pending_available")
            .HasFilter("processed_at IS NULL AND dead_lettered_at IS NULL");
        builder.HasIndex(item => new { item.LockedUntil, item.Id })
            .HasDatabaseName("ix_notification_outbox_lease_expiry")
            .HasFilter("processed_at IS NULL AND dead_lettered_at IS NULL AND locked_until IS NOT NULL");
        builder.HasIndex(item => new { item.DeadLetteredAt, item.Id })
            .IsDescending(true, true)
            .HasDatabaseName("ix_notification_outbox_dead_letter")
            .HasFilter("dead_lettered_at IS NOT NULL");
        builder.HasIndex(item => new
            { item.SourceAggregateType, item.SourceAggregateId, item.SourceAggregateVersion })
            .HasDatabaseName("ix_notification_outbox_aggregate_order");
        builder.HasIndex(item => new { item.RecipientUserId, item.Id })
            .HasDatabaseName("ix_notification_outbox_recipient");
        builder.HasIndex(item => new { item.ActorUserId, item.Id })
            .HasDatabaseName("ix_notification_outbox_actor")
            .HasFilter("actor_user_id IS NOT NULL");
    }
}

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.HasStorageParameter("fillfactor", 50);
        builder.ToTable("notifications", table =>
        {
            table.HasCheckConstraint("ck_notifications_type",
                "type IN ('COMMENT_REPLY_CREATED','COMMENT_LIKE_CREATED','CREATOR_CONTENT_COMMENT_CREATED','CREATOR_FOLLOW_CREATED','MODERATION_REPORT_RESOLVED','MODERATION_VISIBILITY_CHANGED')");
            table.HasCheckConstraint("ck_notifications_target_type",
                "target_type IN ('COMMENT','STORY','EPISODE','CREATOR_PROFILE','USER_PROFILE','MODERATION_REPORT')");
            table.HasCheckConstraint("ck_notifications_hash_length", "octet_length(deduplication_key) = 32");
            table.HasCheckConstraint("ck_notifications_timestamp_order", "read_at IS NULL OR read_at >= created_at");
            table.HasCheckConstraint("ck_notifications_snapshots",
                "(actor_display_snapshot IS NULL OR (char_length(actor_display_snapshot) <= 100 AND actor_display_snapshot IS NFC NORMALIZED AND actor_display_snapshot !~ '[[:cntrl:]]')) AND " +
                "(target_title_snapshot IS NULL OR (char_length(target_title_snapshot) <= 200 AND target_title_snapshot IS NFC NORMALIZED AND target_title_snapshot !~ '[[:cntrl:]]'))");
            table.HasCheckConstraint("ck_notifications_outcome",
                "(type = 'MODERATION_REPORT_RESOLVED' AND target_type = 'MODERATION_REPORT' AND outcome_code IN ('DISMISSED','ACTION_TAKEN')) OR " +
                "(type = 'MODERATION_VISIBILITY_CHANGED' AND outcome_code IN ('HIDDEN','RESTORED')) OR " +
                "(type NOT IN ('MODERATION_REPORT_RESOLVED','MODERATION_VISIBILITY_CHANGED') AND outcome_code IS NULL)");
            table.HasCheckConstraint("ck_notifications_route",
                "target_route_snapshot IS NULL OR (char_length(target_route_snapshot) <= 512 AND target_route_snapshot LIKE '/%' AND target_route_snapshot NOT LIKE '//%' AND target_route_snapshot !~ '[?\\\\[:cntrl:]]' AND (target_route_snapshot LIKE '/stories/%/%' OR target_route_snapshot LIKE '/read-novel/%/%/%' OR target_route_snapshot LIKE '/read-comic/%/%/%' OR target_route_snapshot LIKE '/watch-video/%/%/%'))");
        });

        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).HasColumnName("id");
        builder.Property(item => item.RecipientUserId).HasColumnName("recipient_user_id");
        builder.Property(item => item.Type).HasColumnName("type").HasMaxLength(60)
            .HasConversion(value => NotificationWireNames.EventType(value), value => NotificationWireNames.EventType(value));
        builder.Property(item => item.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(item => item.ActorDisplaySnapshot).HasColumnName("actor_display_snapshot").HasMaxLength(100);
        builder.Property(item => item.TargetType).HasColumnName("target_type").HasMaxLength(30)
            .HasConversion(value => NotificationWireNames.TargetType(value), value => NotificationWireNames.TargetType(value));
        builder.Property(item => item.TargetId).HasColumnName("target_id");
        builder.Property(item => item.TargetTitleSnapshot).HasColumnName("target_title_snapshot").HasMaxLength(200);
        builder.Property(item => item.TargetRouteSnapshot).HasColumnName("target_route_snapshot").HasMaxLength(512);
        builder.Property(item => item.OutcomeCode).HasColumnName("outcome_code").HasMaxLength(20)
            .HasConversion(
                value => value.HasValue ? NotificationWireNames.Outcome(value.Value) : null,
                value => value == null ? null : NotificationWireNames.Outcome(value));
        builder.Property(item => item.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(item => item.ReadAt).HasColumnName("read_at").HasColumnType("timestamptz");
        builder.Property(item => item.SourceEventId).HasColumnName("source_event_id");
        builder.Property(item => item.DeduplicationKey).HasColumnName("deduplication_key").HasColumnType("bytea");

        builder.HasOne<User>().WithMany().HasForeignKey(item => item.RecipientUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(item => item.ActorUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(item => new { item.RecipientUserId, item.CreatedAt, item.Id },
                "IX_Notifications_AllFeed")
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_notifications_recipient_created_id");
        builder.HasIndex(item => item.SourceEventId).IsUnique()
            .HasDatabaseName("ux_notifications_source_event_id");
        builder.HasIndex(item => new { item.RecipientUserId, item.DeduplicationKey }).IsUnique()
            .HasDatabaseName("ux_notifications_recipient_deduplication_key");
        builder.HasIndex(item => new { item.ActorUserId, item.Id })
            .HasDatabaseName("ix_notifications_actor")
            .HasFilter("actor_user_id IS NOT NULL");
    }
}
