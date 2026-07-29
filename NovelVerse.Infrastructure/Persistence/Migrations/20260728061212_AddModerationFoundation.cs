using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddModerationFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "role",
                table: "users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "User");

            migrationBuilder.AddColumn<Guid>(
                name: "moderated_by_user_id",
                table: "user_profiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "moderation_updated_at",
                table: "user_profiles",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "moderation_version",
                table: "user_profiles",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "moderation_visibility",
                table: "user_profiles",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Visible");

            migrationBuilder.AddColumn<Guid>(
                name: "moderated_by_user_id",
                table: "stories",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "moderation_updated_at",
                table: "stories",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "moderation_version",
                table: "stories",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "moderation_visibility",
                table: "stories",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Visible");

            migrationBuilder.AddColumn<Guid>(
                name: "moderated_by_user_id",
                table: "episodes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "moderation_updated_at",
                table: "episodes",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "moderation_version",
                table: "episodes",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "moderation_visibility",
                table: "episodes",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Visible");

            migrationBuilder.CreateTable(
                name: "moderation_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reporter_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    assigned_moderator_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolution_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_moderation_reports", x => x.id);
                    table.ForeignKey(
                        name: "FK_moderation_reports_users_assigned_moderator_user_id",
                        column: x => x.assigned_moderator_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_moderation_reports_users_reporter_user_id",
                        column: x => x.reporter_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "moderation_audits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    moderator_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    target_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    report_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    previous_state = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    new_state = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_moderation_audits", x => x.id);
                    table.ForeignKey(
                        name: "FK_moderation_audits_moderation_reports_report_id",
                        column: x => x.report_id,
                        principalTable: "moderation_reports",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_moderation_audits_users_moderator_user_id",
                        column: x => x.moderator_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_profiles_moderated_by_user_id",
                table: "user_profiles",
                column: "moderated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_stories_moderated_by_user_id",
                table: "stories",
                column: "moderated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_stories_status_visibility_moderation_visibility_published_at",
                table: "stories",
                columns: new[] { "status", "visibility", "moderation_visibility", "published_at" });

            migrationBuilder.CreateIndex(
                name: "IX_episodes_moderated_by_user_id",
                table: "episodes",
                column: "moderated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_episodes_story_id_status_visibility_moderation_visibility_p~",
                table: "episodes",
                columns: new[] { "story_id", "status", "visibility", "moderation_visibility", "published_at" });

            migrationBuilder.CreateIndex(
                name: "IX_moderation_audits_moderator_user_id",
                table: "moderation_audits",
                column: "moderator_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_moderation_audits_operation_id",
                table: "moderation_audits",
                column: "operation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_moderation_audits_report_id",
                table: "moderation_audits",
                column: "report_id");

            migrationBuilder.CreateIndex(
                name: "IX_moderation_audits_target_type_target_id_created_at",
                table: "moderation_audits",
                columns: new[] { "target_type", "target_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_moderation_reports_assigned_moderator_user_id",
                table: "moderation_reports",
                column: "assigned_moderator_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_moderation_reports_reporter_user_id_created_at",
                table: "moderation_reports",
                columns: new[] { "reporter_user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_moderation_reports_reporter_user_id_target_type_target_id_r~",
                table: "moderation_reports",
                columns: new[] { "reporter_user_id", "target_type", "target_id", "reason" },
                unique: true,
                filter: "\"status\" IN ('Open', 'UnderReview')");

            migrationBuilder.CreateIndex(
                name: "IX_moderation_reports_status_created_at",
                table: "moderation_reports",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_moderation_reports_target_type_target_id",
                table: "moderation_reports",
                columns: new[] { "target_type", "target_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_episodes_users_moderated_by_user_id",
                table: "episodes",
                column: "moderated_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_stories_users_moderated_by_user_id",
                table: "stories",
                column: "moderated_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_user_profiles_users_moderated_by_user_id",
                table: "user_profiles",
                column: "moderated_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_episodes_users_moderated_by_user_id",
                table: "episodes");

            migrationBuilder.DropForeignKey(
                name: "FK_stories_users_moderated_by_user_id",
                table: "stories");

            migrationBuilder.DropForeignKey(
                name: "FK_user_profiles_users_moderated_by_user_id",
                table: "user_profiles");

            migrationBuilder.DropTable(
                name: "moderation_audits");

            migrationBuilder.DropTable(
                name: "moderation_reports");

            migrationBuilder.DropIndex(
                name: "IX_user_profiles_moderated_by_user_id",
                table: "user_profiles");

            migrationBuilder.DropIndex(
                name: "IX_stories_moderated_by_user_id",
                table: "stories");

            migrationBuilder.DropIndex(
                name: "IX_stories_status_visibility_moderation_visibility_published_at",
                table: "stories");

            migrationBuilder.DropIndex(
                name: "IX_episodes_moderated_by_user_id",
                table: "episodes");

            migrationBuilder.DropIndex(
                name: "IX_episodes_story_id_status_visibility_moderation_visibility_p~",
                table: "episodes");

            migrationBuilder.DropColumn(
                name: "role",
                table: "users");

            migrationBuilder.DropColumn(
                name: "moderated_by_user_id",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "moderation_updated_at",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "moderation_version",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "moderation_visibility",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "moderated_by_user_id",
                table: "stories");

            migrationBuilder.DropColumn(
                name: "moderation_updated_at",
                table: "stories");

            migrationBuilder.DropColumn(
                name: "moderation_version",
                table: "stories");

            migrationBuilder.DropColumn(
                name: "moderation_visibility",
                table: "stories");

            migrationBuilder.DropColumn(
                name: "moderated_by_user_id",
                table: "episodes");

            migrationBuilder.DropColumn(
                name: "moderation_updated_at",
                table: "episodes");

            migrationBuilder.DropColumn(
                name: "moderation_version",
                table: "episodes");

            migrationBuilder.DropColumn(
                name: "moderation_visibility",
                table: "episodes");
        }
    }
}
