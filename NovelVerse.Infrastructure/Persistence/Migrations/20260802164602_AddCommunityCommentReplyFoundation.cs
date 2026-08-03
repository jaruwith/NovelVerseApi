using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NovelVerse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCommunityCommentReplyFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "community_threads",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    story_id = table.Column<Guid>(type: "uuid", nullable: true),
                    episode_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_community_threads", x => x.id);
                    table.CheckConstraint("ck_community_threads_exactly_one_target", "num_nonnulls(story_id, episode_id) = 1");
                    table.ForeignKey(
                        name: "FK_community_threads_episodes_episode_id",
                        column: x => x.episode_id,
                        principalTable: "episodes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_community_threads_stories_story_id",
                        column: x => x.story_id,
                        principalTable: "stories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "comments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    thread_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_comment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    author_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    is_spoiler = table.Column<bool>(type: "boolean", nullable: false),
                    deletion_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    moderation_visibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Visible"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    moderation_updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    moderated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    creation_idempotency_key_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    creation_request_hash = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_comments", x => x.id);
                    table.UniqueConstraint("ak_comments_id_thread_id", x => new { x.id, x.thread_id });
                    table.CheckConstraint("ck_comments_idempotency_hash_lengths", "octet_length(creation_idempotency_key_hash) = 32 AND octet_length(creation_request_hash) = 32");
                    table.CheckConstraint("ck_comments_parent_not_self", "parent_comment_id IS NULL OR parent_comment_id <> id");
                    table.CheckConstraint("ck_comments_state", "(deletion_kind = 'None' AND author_user_id IS NOT NULL AND body IS NOT NULL AND length(btrim(body)) > 0 AND deleted_at IS NULL) OR (deletion_kind = 'Author' AND author_user_id IS NOT NULL AND body IS NULL AND is_spoiler = FALSE AND deleted_at IS NOT NULL) OR (deletion_kind = 'Account' AND author_user_id IS NULL AND body IS NULL AND is_spoiler = FALSE AND deleted_at IS NOT NULL)");
                    table.CheckConstraint("ck_comments_timestamp_order", "updated_at >= created_at AND (edited_at IS NULL OR edited_at >= created_at) AND (deleted_at IS NULL OR deleted_at >= created_at) AND (moderation_updated_at IS NULL OR moderation_updated_at >= created_at)");
                    table.CheckConstraint("ck_comments_version_nonnegative", "version >= 0");
                    table.ForeignKey(
                        name: "FK_comments_comments_parent_comment_id_thread_id",
                        columns: x => new { x.parent_comment_id, x.thread_id },
                        principalTable: "comments",
                        principalColumns: new[] { "id", "thread_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_comments_community_threads_thread_id",
                        column: x => x.thread_id,
                        principalTable: "community_threads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_comments_users_author_user_id",
                        column: x => x.author_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_comments_users_moderated_by_user_id",
                        column: x => x.moderated_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_comments_author_id",
                table: "comments",
                columns: new[] { "author_user_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_comments_moderated_by_user_id",
                table: "comments",
                column: "moderated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_comments_recent_duplicate",
                table: "comments",
                columns: new[] { "author_user_id", "thread_id", "parent_comment_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_comments_parent_thread_created_id",
                table: "comments",
                columns: new[] { "parent_comment_id", "thread_id", "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_comments_visible_roots_thread_created_id",
                table: "comments",
                columns: new[] { "thread_id", "created_at", "id" },
                filter: "parent_comment_id IS NULL AND moderation_visibility = 'Visible'");

            migrationBuilder.CreateIndex(
                name: "ux_comments_author_idempotency",
                table: "comments",
                columns: new[] { "author_user_id", "creation_idempotency_key_hash" },
                unique: true,
                filter: "author_user_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_community_threads_episode_id",
                table: "community_threads",
                column: "episode_id",
                unique: true,
                filter: "episode_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_community_threads_story_id",
                table: "community_threads",
                column: "story_id",
                unique: true,
                filter: "story_id IS NOT NULL");

            migrationBuilder.Sql(
                """
                CREATE FUNCTION enforce_comment_one_level_reply()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                DECLARE
                    parent_parent_id uuid;
                BEGIN
                    IF TG_OP = 'UPDATE' AND
                       (NEW.thread_id IS DISTINCT FROM OLD.thread_id OR
                        NEW.parent_comment_id IS DISTINCT FROM OLD.parent_comment_id) THEN
                        RAISE EXCEPTION 'A Comment cannot change its Thread or root/reply position.'
                            USING ERRCODE = '23514',
                                  CONSTRAINT = 'ck_comments_immutable_thread_parent';
                    END IF;

                    IF NEW.parent_comment_id IS NOT NULL THEN
                        IF NEW.parent_comment_id = NEW.id THEN
                            RAISE EXCEPTION 'A Comment cannot reply to itself.'
                                USING ERRCODE = '23514',
                                      CONSTRAINT = 'ck_comments_parent_not_self';
                        END IF;

                        SELECT parent.parent_comment_id
                        INTO parent_parent_id
                        FROM comments AS parent
                        WHERE parent.id = NEW.parent_comment_id
                          AND parent.thread_id = NEW.thread_id
                        FOR KEY SHARE;

                        IF NOT FOUND THEN
                            RAISE EXCEPTION 'A Reply parent must exist in the same Community Thread.'
                                USING ERRCODE = '23503',
                                      CONSTRAINT = 'fk_comments_parent_same_thread';
                        END IF;

                        IF parent_parent_id IS NOT NULL THEN
                            RAISE EXCEPTION 'Replies may target only root Comments.'
                                USING ERRCODE = '23514',
                                      CONSTRAINT = 'ck_comments_parent_is_root';
                        END IF;
                    END IF;

                    RETURN NEW;
                END
                $function$;

                CREATE TRIGGER trg_comments_one_level_reply
                BEFORE INSERT OR UPDATE OF thread_id, parent_comment_id
                ON comments
                FOR EACH ROW
                EXECUTE FUNCTION enforce_comment_one_level_reply();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS trg_comments_one_level_reply ON comments;
                DROP FUNCTION IF EXISTS enforce_comment_one_level_reply();
                """);

            migrationBuilder.DropTable(
                name: "comments");

            migrationBuilder.DropTable(
                name: "community_threads");
        }
    }
}
