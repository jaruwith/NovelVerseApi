using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EnforceCommunityReportEvidenceIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_comment_report_evidence_moderation_reports_report_id",
                table: "comment_report_evidence");

            migrationBuilder.DropIndex(
                name: "IX_comment_likes_user_id",
                table: "comment_likes");

            migrationBuilder.AddColumn<string>(
                name: "target_type",
                table: "comment_report_evidence",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Comment");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_moderation_reports_id_target_type_target_id",
                table: "moderation_reports",
                columns: new[] { "id", "target_type", "target_id" });

            migrationBuilder.CreateIndex(
                name: "IX_comment_report_evidence_report_id_target_type_comment_id",
                table: "comment_report_evidence",
                columns: new[] { "report_id", "target_type", "comment_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_comment_report_evidence_integrity_hash_length",
                table: "comment_report_evidence",
                sql: "octet_length(integrity_hash) = 32");

            migrationBuilder.AddCheckConstraint(
                name: "ck_comment_report_evidence_target_type",
                table: "comment_report_evidence",
                sql: "target_type = 'Comment'");

            migrationBuilder.AddForeignKey(
                name: "FK_comment_report_evidence_moderation_reports_report_id_target~",
                table: "comment_report_evidence",
                columns: new[] { "report_id", "target_type", "comment_id" },
                principalTable: "moderation_reports",
                principalColumns: new[] { "id", "target_type", "target_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    RAISE EXCEPTION 'Downgrade is intentionally blocked: the prior migration fabricates reporter identity for privacy-unlinked reports.';
                END
                $$;
                """);
        }
    }
}
