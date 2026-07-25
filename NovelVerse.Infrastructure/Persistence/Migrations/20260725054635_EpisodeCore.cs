using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EpisodeCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "reading_mode",
                table: "stories",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Vertical");

            migrationBuilder.AddColumn<string>(
                name: "story_type",
                table: "stories",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Novel");

            migrationBuilder.CreateTable(
                name: "episodes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    slug = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    episode_number = table.Column<int>(type: "integer", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    visibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    synopsis = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_episodes", x => x.id);
                    table.ForeignKey(
                        name: "FK_episodes_stories_story_id",
                        column: x => x.story_id,
                        principalTable: "stories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_episodes_published_at",
                table: "episodes",
                column: "published_at");

            migrationBuilder.CreateIndex(
                name: "IX_episodes_sort_order",
                table: "episodes",
                column: "sort_order");

            migrationBuilder.CreateIndex(
                name: "IX_episodes_status",
                table: "episodes",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "IX_episodes_story_id",
                table: "episodes",
                column: "story_id");

            migrationBuilder.CreateIndex(
                name: "IX_episodes_story_id_episode_number",
                table: "episodes",
                columns: new[] { "story_id", "episode_number" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_episodes_story_id_slug",
                table: "episodes",
                columns: new[] { "story_id", "slug" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_episodes_story_id_status_visibility_sort_order",
                table: "episodes",
                columns: new[] { "story_id", "status", "visibility", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "IX_episodes_visibility",
                table: "episodes",
                column: "visibility");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "episodes");

            migrationBuilder.DropColumn(
                name: "reading_mode",
                table: "stories");

            migrationBuilder.DropColumn(
                name: "story_type",
                table: "stories");
        }
    }
}
