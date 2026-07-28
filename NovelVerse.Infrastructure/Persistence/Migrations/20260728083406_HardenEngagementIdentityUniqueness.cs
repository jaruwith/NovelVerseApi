using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenEngagementIdentityUniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_engagement_sessions_client_session_key_viewer_kind_user_id_~",
                table: "engagement_sessions");

            migrationBuilder.DropIndex(
                name: "IX_engagement_sessions_start_idempotency_key_viewer_kind_user_~",
                table: "engagement_sessions");

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_client_session_key_viewer_kind_user_id_~",
                table: "engagement_sessions",
                columns: new[] { "client_session_key", "viewer_kind", "user_id", "anonymous_viewer_digest" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_start_idempotency_key_viewer_kind_user_~",
                table: "engagement_sessions",
                columns: new[] { "start_idempotency_key", "viewer_kind", "user_id", "anonymous_viewer_digest" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_engagement_sessions_client_session_key_viewer_kind_user_id_~",
                table: "engagement_sessions");

            migrationBuilder.DropIndex(
                name: "IX_engagement_sessions_start_idempotency_key_viewer_kind_user_~",
                table: "engagement_sessions");

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_client_session_key_viewer_kind_user_id_~",
                table: "engagement_sessions",
                columns: new[] { "client_session_key", "viewer_kind", "user_id", "anonymous_viewer_digest" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_engagement_sessions_start_idempotency_key_viewer_kind_user_~",
                table: "engagement_sessions",
                columns: new[] { "start_idempotency_key", "viewer_kind", "user_id", "anonymous_viewer_digest" },
                unique: true);
        }
    }
}
