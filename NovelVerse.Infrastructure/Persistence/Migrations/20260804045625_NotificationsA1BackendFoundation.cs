using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NotificationsA1BackendFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "notification_outbox_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    schema_version = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    available_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_display_snapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    recipient_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_aggregate_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    source_aggregate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_aggregate_version = table.Column<int>(type: "integer", nullable: false),
                    deduplication_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    locked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    dead_lettered_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    processing_outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    last_error_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    last_error_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_outbox_events", x => x.id);
                    table.CheckConstraint("ck_notification_outbox_actor_snapshot", "actor_display_snapshot IS NULL OR (char_length(actor_display_snapshot) <= 100 AND actor_display_snapshot IS NFC NORMALIZED AND actor_display_snapshot !~ '[[:cntrl:]]')");
                    table.CheckConstraint("ck_notification_outbox_error_code", "last_error_code IS NULL OR last_error_code IN ('TRANSIENT_DATABASE','INVALID_EVENT_TYPE','UNSUPPORTED_SCHEMA','INVALID_PAYLOAD','INTEGRITY_CONFLICT','LEASE_EXPIRED')");
                    table.CheckConstraint("ck_notification_outbox_error_pair", "(last_error_code IS NULL) = (last_error_at IS NULL)");
                    table.CheckConstraint("ck_notification_outbox_event_type", "event_type IN ('COMMENT_REPLY_CREATED','COMMENT_LIKE_CREATED','CREATOR_CONTENT_COMMENT_CREATED','CREATOR_FOLLOW_CREATED','MODERATION_REPORT_RESOLVED','MODERATION_VISIBILITY_CHANGED')");
                    table.CheckConstraint("ck_notification_outbox_hash_length", "octet_length(deduplication_key) = 32");
                    table.CheckConstraint("ck_notification_outbox_lease_pair", "(locked_by IS NULL) = (locked_until IS NULL)");
                    table.CheckConstraint("ck_notification_outbox_payload", "jsonb_typeof(payload) = 'object' AND octet_length(payload::text) <= 4096");
                    table.CheckConstraint("ck_notification_outbox_schema_version", "schema_version = 1");
                    table.CheckConstraint("ck_notification_outbox_source_type", "source_aggregate_type IN ('COMMENT','COMMENT_LIKE','CREATOR_FOLLOW','MODERATION_REPORT','MODERATION_OPERATION')");
                    table.CheckConstraint("ck_notification_outbox_state", "(processed_at IS NULL AND dead_lettered_at IS NULL AND processing_outcome IS NULL) OR (processed_at IS NOT NULL AND dead_lettered_at IS NULL AND processing_outcome IN ('MATERIALIZED','SUPPRESSED')) OR (processed_at IS NULL AND dead_lettered_at IS NOT NULL AND processing_outcome IS NULL)");
                    table.CheckConstraint("ck_notification_outbox_target_type", "target_type IN ('COMMENT','STORY','EPISODE','CREATOR_PROFILE','USER_PROFILE','MODERATION_REPORT')");
                    table.CheckConstraint("ck_notification_outbox_terminal_unleased", "(processed_at IS NULL AND dead_lettered_at IS NULL) OR (locked_by IS NULL AND locked_until IS NULL)");
                    table.CheckConstraint("ck_notification_outbox_timestamp_order", "available_at >= occurred_at AND (locked_until IS NULL OR locked_until >= occurred_at) AND (processed_at IS NULL OR processed_at >= occurred_at) AND (dead_lettered_at IS NULL OR dead_lettered_at >= occurred_at) AND (last_error_at IS NULL OR last_error_at >= occurred_at)");
                    table.CheckConstraint("ck_notification_outbox_versions_attempts", "source_aggregate_version > 0 AND attempt_count >= 0 AND attempt_count <= 8");
                    table.ForeignKey(
                        name: "FK_notification_outbox_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_notification_outbox_events_users_recipient_user_id",
                        column: x => x.recipient_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    recipient_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_display_snapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    target_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_title_snapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    target_route_snapshot = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    outcome_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    source_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deduplication_key = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                    table.CheckConstraint("ck_notifications_hash_length", "octet_length(deduplication_key) = 32");
                    table.CheckConstraint("ck_notifications_outcome", "(type = 'MODERATION_REPORT_RESOLVED' AND target_type = 'MODERATION_REPORT' AND outcome_code IN ('DISMISSED','ACTION_TAKEN')) OR (type = 'MODERATION_VISIBILITY_CHANGED' AND outcome_code IN ('HIDDEN','RESTORED')) OR (type NOT IN ('MODERATION_REPORT_RESOLVED','MODERATION_VISIBILITY_CHANGED') AND outcome_code IS NULL)");
                    table.CheckConstraint("ck_notifications_route", "target_route_snapshot IS NULL OR (char_length(target_route_snapshot) <= 512 AND target_route_snapshot LIKE '/%' AND target_route_snapshot NOT LIKE '//%' AND target_route_snapshot !~ '[?\\\\[:cntrl:]]' AND (target_route_snapshot LIKE '/stories/%/%' OR target_route_snapshot LIKE '/read-novel/%/%/%' OR target_route_snapshot LIKE '/read-comic/%/%/%' OR target_route_snapshot LIKE '/watch-video/%/%/%'))");
                    table.CheckConstraint("ck_notifications_snapshots", "(actor_display_snapshot IS NULL OR (char_length(actor_display_snapshot) <= 100 AND actor_display_snapshot IS NFC NORMALIZED AND actor_display_snapshot !~ '[[:cntrl:]]')) AND (target_title_snapshot IS NULL OR (char_length(target_title_snapshot) <= 200 AND target_title_snapshot IS NFC NORMALIZED AND target_title_snapshot !~ '[[:cntrl:]]'))");
                    table.CheckConstraint("ck_notifications_target_type", "target_type IN ('COMMENT','STORY','EPISODE','CREATOR_PROFILE','USER_PROFILE','MODERATION_REPORT')");
                    table.CheckConstraint("ck_notifications_timestamp_order", "read_at IS NULL OR read_at >= created_at");
                    table.CheckConstraint("ck_notifications_type", "type IN ('COMMENT_REPLY_CREATED','COMMENT_LIKE_CREATED','CREATOR_CONTENT_COMMENT_CREATED','CREATOR_FOLLOW_CREATED','MODERATION_REPORT_RESOLVED','MODERATION_VISIBILITY_CHANGED')");
                    table.ForeignKey(
                        name: "FK_notifications_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_notifications_users_recipient_user_id",
                        column: x => x.recipient_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_notification_outbox_actor",
                table: "notification_outbox_events",
                columns: new[] { "actor_user_id", "id" },
                filter: "actor_user_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_outbox_aggregate_order",
                table: "notification_outbox_events",
                columns: new[] { "source_aggregate_type", "source_aggregate_id", "source_aggregate_version" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_outbox_dead_letter",
                table: "notification_outbox_events",
                columns: new[] { "dead_lettered_at", "id" },
                descending: new bool[0],
                filter: "dead_lettered_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_outbox_lease_expiry",
                table: "notification_outbox_events",
                columns: new[] { "locked_until", "id" },
                filter: "processed_at IS NULL AND dead_lettered_at IS NULL AND locked_until IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_outbox_pending_available",
                table: "notification_outbox_events",
                columns: new[] { "available_at", "occurred_at", "id" },
                filter: "processed_at IS NULL AND dead_lettered_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notification_outbox_recipient",
                table: "notification_outbox_events",
                columns: new[] { "recipient_user_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_notification_outbox_deduplication_key",
                table: "notification_outbox_events",
                column: "deduplication_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_actor",
                table: "notifications",
                columns: new[] { "actor_user_id", "id" },
                filter: "actor_user_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_recipient_created_id",
                table: "notifications",
                columns: new[] { "recipient_user_id", "created_at", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_unread_recipient_created_id",
                table: "notifications",
                columns: new[] { "recipient_user_id", "created_at", "id" },
                descending: new[] { false, true, true },
                filter: "read_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_notifications_recipient_deduplication_key",
                table: "notifications",
                columns: new[] { "recipient_user_id", "deduplication_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_notifications_source_event_id",
                table: "notifications",
                column: "source_event_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notification_outbox_events");

            migrationBuilder.DropTable(
                name: "notifications");
        }
    }
}
