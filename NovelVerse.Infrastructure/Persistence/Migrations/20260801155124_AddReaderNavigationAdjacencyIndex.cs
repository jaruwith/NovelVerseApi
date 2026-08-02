using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReaderNavigationAdjacencyIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_episodes_reader_navigation_adjacency",
                table: "episodes",
                columns: new[] { "story_id", "sort_order", "episode_number", "id" },
                filter: "deleted_at IS NULL AND status = 'Published' AND visibility = 'Public' AND moderation_visibility = 'Visible'")
                .Annotation("Npgsql:IndexInclude", new[] { "title", "slug" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_episodes_reader_navigation_adjacency",
                table: "episodes");
        }
    }
}
