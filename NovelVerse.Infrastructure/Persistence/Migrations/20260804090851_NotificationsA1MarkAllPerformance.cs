using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NotificationsA1MarkAllPerformance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_notifications_unread_recipient_created_id",
                table: "notifications");

            migrationBuilder.AlterTable(
                name: "notifications")
                .Annotation("Npgsql:StorageParameter:fillfactor", 50);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterTable(
                name: "notifications")
                .OldAnnotation("Npgsql:StorageParameter:fillfactor", 50);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_unread_recipient_created_id",
                table: "notifications",
                columns: new[] { "recipient_user_id", "created_at", "id" },
                descending: new[] { false, true, true },
                filter: "read_at IS NULL");
        }
    }
}
