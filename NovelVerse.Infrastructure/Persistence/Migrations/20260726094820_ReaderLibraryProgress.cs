using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReaderLibraryProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "reading_progress",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: false),
                    episode_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_accessed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reading_progress", x => x.id);
                    table.ForeignKey(
                        name: "FK_reading_progress_episodes_episode_id",
                        column: x => x.episode_id,
                        principalTable: "episodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reading_progress_stories_story_id",
                        column: x => x.story_id,
                        principalTable: "stories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reading_progress_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "story_bookmarks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_story_bookmarks", x => x.id);
                    table.ForeignKey(
                        name: "FK_story_bookmarks_stories_story_id",
                        column: x => x.story_id,
                        principalTable: "stories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_story_bookmarks_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_reading_progress_episode_id",
                table: "reading_progress",
                column: "episode_id");

            migrationBuilder.CreateIndex(
                name: "IX_reading_progress_story_id",
                table: "reading_progress",
                column: "story_id");

            migrationBuilder.CreateIndex(
                name: "IX_reading_progress_user_id_last_accessed_at",
                table: "reading_progress",
                columns: new[] { "user_id", "last_accessed_at" });

            migrationBuilder.CreateIndex(
                name: "IX_reading_progress_user_id_story_id",
                table: "reading_progress",
                columns: new[] { "user_id", "story_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_story_bookmarks_story_id",
                table: "story_bookmarks",
                column: "story_id");

            migrationBuilder.CreateIndex(
                name: "IX_story_bookmarks_user_id_created_at",
                table: "story_bookmarks",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_story_bookmarks_user_id_story_id",
                table: "story_bookmarks",
                columns: new[] { "user_id", "story_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reading_progress");

            migrationBuilder.DropTable(
                name: "story_bookmarks");
        }
    }
}
