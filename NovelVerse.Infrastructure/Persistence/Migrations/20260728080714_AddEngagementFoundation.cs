using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEngagementFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "engagement_daily_viewers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    utc_date = table.Column<DateOnly>(type: "date", nullable: false),
                    target_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: false),
                    episode_id = table.Column<Guid>(type: "uuid", nullable: true),
                    viewer_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    anonymous_viewer_digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    first_viewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_engagement_daily_viewers", x => x.id);
                    table.CheckConstraint("ck_engagement_daily_viewer_identity", "(viewer_kind = 'Authenticated' AND user_id IS NOT NULL AND anonymous_viewer_digest IS NULL) OR (viewer_kind = 'Anonymous' AND user_id IS NULL AND anonymous_viewer_digest IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "engagement_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: false),
                    episode_id = table.Column<Guid>(type: "uuid", nullable: true),
                    story_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    content_revision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    viewer_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    anonymous_viewer_digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    client_session_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    start_idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    start_request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    accepted_active_seconds = table.Column<int>(type: "integer", nullable: false),
                    highest_accepted_progress = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    qualified_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    counted_view = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_engagement_sessions", x => x.id);
                    table.CheckConstraint("ck_engagement_session_viewer", "(viewer_kind = 'Authenticated' AND user_id IS NOT NULL AND anonymous_viewer_digest IS NULL) OR (viewer_kind = 'Anonymous' AND user_id IS NULL AND anonymous_viewer_digest IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_engagement_sessions_episodes_episode_id",
                        column: x => x.episode_id,
                        principalTable: "episodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_engagement_sessions_stories_story_id",
                        column: x => x.story_id,
                        principalTable: "stories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_engagement_sessions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "episode_engagement_daily",
                columns: table => new
                {
                    utc_date = table.Column<DateOnly>(type: "date", nullable: false),
                    episode_id = table.Column<Guid>(type: "uuid", nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_starts = table.Column<long>(type: "bigint", nullable: false),
                    qualified_views = table.Column<long>(type: "bigint", nullable: false),
                    unique_viewers = table.Column<long>(type: "bigint", nullable: false),
                    accepted_active_seconds = table.Column<long>(type: "bigint", nullable: false),
                    completion_count = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_episode_engagement_daily", x => new { x.utc_date, x.episode_id });
                    table.ForeignKey(
                        name: "FK_episode_engagement_daily_episodes_episode_id",
                        column: x => x.episode_id,
                        principalTable: "episodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "story_engagement_daily",
                columns: table => new
                {
                    utc_date = table.Column<DateOnly>(type: "date", nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: false),
                    story_view_count = table.Column<long>(type: "bigint", nullable: false),
                    story_unique_viewer_count = table.Column<long>(type: "bigint", nullable: false),
                    episode_session_starts = table.Column<long>(type: "bigint", nullable: false),
                    qualified_episode_views = table.Column<long>(type: "bigint", nullable: false),
                    episode_unique_viewers = table.Column<long>(type: "bigint", nullable: false),
                    accepted_active_seconds = table.Column<long>(type: "bigint", nullable: false),
                    completion_count = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_story_engagement_daily", x => new { x.utc_date, x.story_id });
                    table.ForeignKey(
                        name: "FK_story_engagement_daily_stories_story_id",
                        column: x => x.story_id,
                        principalTable: "stories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "engagement_activity_facts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    canonical_request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    activity_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    accepted_active_seconds = table.Column<int>(type: "integer", nullable: false),
                    accepted_progress = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    qualified_transition = table.Column<bool>(type: "boolean", nullable: false),
                    completion_transition = table.Column<bool>(type: "boolean", nullable: false),
                    server_accepted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_engagement_activity_facts", x => x.id);
                    table.ForeignKey(
                        name: "FK_engagement_activity_facts_engagement_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "engagement_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_engagement_activity_facts_created_at",
                table: "engagement_activity_facts",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_engagement_activity_facts_session_id_idempotency_key",
                table: "engagement_activity_facts",
                columns: new[] { "session_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_engagement_activity_facts_session_id_sequence",
                table: "engagement_activity_facts",
                columns: new[] { "session_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_engagement_daily_viewers_anonymous_viewer_digest_created_at",
                table: "engagement_daily_viewers",
                columns: new[] { "anonymous_viewer_digest", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_engagement_daily_viewers_user_id_created_at",
                table: "engagement_daily_viewers",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_engagement_daily_viewers_utc_date_target_type_story_id_epis~",
                table: "engagement_daily_viewers",
                columns: new[] { "utc_date", "target_type", "story_id", "episode_id", "viewer_kind", "user_id", "anonymous_viewer_digest" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_anonymous_viewer_digest_created_at",
                table: "engagement_sessions",
                columns: new[] { "anonymous_viewer_digest", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_client_session_key_viewer_kind_user_id_~",
                table: "engagement_sessions",
                columns: new[] { "client_session_key", "viewer_kind", "user_id", "anonymous_viewer_digest" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_episode_id",
                table: "engagement_sessions",
                column: "episode_id");

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_start_idempotency_key_viewer_kind_user_~",
                table: "engagement_sessions",
                columns: new[] { "start_idempotency_key", "viewer_kind", "user_id", "anonymous_viewer_digest" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_story_id_episode_id_last_activity_at",
                table: "engagement_sessions",
                columns: new[] { "story_id", "episode_id", "last_activity_at" });

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_user_id_created_at",
                table: "engagement_sessions",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_episode_engagement_daily_episode_id_utc_date",
                table: "episode_engagement_daily",
                columns: new[] { "episode_id", "utc_date" });

            migrationBuilder.CreateIndex(
                name: "IX_story_engagement_daily_story_id_utc_date",
                table: "story_engagement_daily",
                columns: new[] { "story_id", "utc_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "engagement_activity_facts");

            migrationBuilder.DropTable(
                name: "engagement_daily_viewers");

            migrationBuilder.DropTable(
                name: "episode_engagement_daily");

            migrationBuilder.DropTable(
                name: "story_engagement_daily");

            migrationBuilder.DropTable(
                name: "engagement_sessions");
        }
    }
}
