using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Comment.DTO;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Domain.Enums;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Infrastructure.Notifications;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class CommunityPersistence(
    NovelVerseDbContext db,
    NotificationProducerSupport notifications,
    INotificationTelemetry telemetry) : ICommunityPersistence
{
    public async Task<CommunityPageData> ListRootsAsync(
        CommunityTargetIdentity target,
        Guid? viewerUserId,
        CommentSort sort,
        CommentCursorPosition? position,
        int take,
        CancellationToken cancellationToken)
    {
        var rows = target.Kind == CommunityTargetKind.Story
            ? await QueryStoryRootsAsync(target, viewerUserId, sort, position, take, cancellationToken)
            : await QueryEpisodeRootsAsync(target, viewerUserId, sort, position, take, cancellationToken);
        return MapPage(rows);
    }

    public async Task<CommunityPageData> ListRepliesAsync(
        Guid rootCommentId,
        Guid? viewerUserId,
        CommentCursorPosition? position,
        int take,
        CancellationToken cancellationToken)
    {
        var hasCursor = position is not null;
        var cursorCreatedAt = position?.CreatedAt ?? DateTimeOffset.UnixEpoch;
        var cursorId = position?.Id ?? Guid.Empty;
        var hasViewer = viewerUserId.HasValue;
        var viewerId = viewerUserId ?? Guid.Empty;

        var rows = await db.Database.SqlQuery<ReadRow>($"""
            WITH story_target AS MATERIALIZED
            (
                SELECT
                    root.id AS root_id,
                    thread.id AS thread_id,
                    'STORY'::text AS target_kind,
                    creator_profile.creator_slug,
                    story.slug AS story_slug,
                    NULL::text AS episode_slug,
                    story.creator_user_id AS target_creator_user_id,
                    root.deletion_kind = 'None' AS root_is_active
                FROM comments AS root
                INNER JOIN community_threads AS thread ON thread.id = root.thread_id
                INNER JOIN stories AS story ON story.id = thread.story_id
                INNER JOIN user_profiles AS creator_profile
                    ON creator_profile.user_id = story.creator_user_id
                WHERE root.id = {rootCommentId}
                    AND root.parent_comment_id IS NULL
                    AND root.moderation_visibility = 'Visible'
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                    AND (
                        root.deletion_kind = 'None'
                        OR EXISTS
                        (
                            SELECT 1 FROM comments AS visible_reply
                            WHERE visible_reply.thread_id = root.thread_id
                                AND visible_reply.parent_comment_id = root.id
                                AND visible_reply.deletion_kind = 'None'
                                AND visible_reply.moderation_visibility = 'Visible'
                        )
                    )
            ),
            episode_target AS MATERIALIZED
            (
                SELECT
                    root.id AS root_id,
                    thread.id AS thread_id,
                    'EPISODE'::text AS target_kind,
                    creator_profile.creator_slug,
                    story.slug AS story_slug,
                    episode.slug AS episode_slug,
                    story.creator_user_id AS target_creator_user_id,
                    root.deletion_kind = 'None' AS root_is_active
                FROM comments AS root
                INNER JOIN community_threads AS thread ON thread.id = root.thread_id
                INNER JOIN episodes AS episode ON episode.id = thread.episode_id
                INNER JOIN stories AS story ON story.id = episode.story_id
                INNER JOIN user_profiles AS creator_profile
                    ON creator_profile.user_id = story.creator_user_id
                WHERE root.id = {rootCommentId}
                    AND root.parent_comment_id IS NULL
                    AND root.moderation_visibility = 'Visible'
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                    AND episode.status = 'Published'
                    AND episode.visibility IN ('Public', 'Unlisted')
                    AND episode.deleted_at IS NULL
                    AND episode.moderation_visibility = 'Visible'
                    AND (
                        root.deletion_kind = 'None'
                        OR EXISTS
                        (
                            SELECT 1 FROM comments AS visible_reply
                            WHERE visible_reply.thread_id = root.thread_id
                                AND visible_reply.parent_comment_id = root.id
                                AND visible_reply.deletion_kind = 'None'
                                AND visible_reply.moderation_visibility = 'Visible'
                        )
                    )
            ),
            target AS MATERIALIZED
            (
                SELECT * FROM story_target
                UNION ALL
                SELECT * FROM episode_target
            )
            SELECT
                target.target_kind AS "TargetKind",
                target.creator_slug AS "CreatorSlug",
                target.story_slug AS "StorySlug",
                target.episode_slug AS "EpisodeSlug",
                item.id AS "CommentId",
                item.parent_comment_id AS "ParentCommentId",
                item.body AS "Body",
                item.is_spoiler AS "IsSpoiler",
                item.deletion_kind AS "DeletionKind",
                item.created_at AS "CreatedAt",
                item.updated_at AS "UpdatedAt",
                item.edited_at AS "EditedAt",
                item.deleted_at AS "DeletedAt",
                item.version AS "Version",
                item.author_display_name AS "AuthorDisplayName",
                item.author_creator_slug AS "AuthorCreatorSlug",
                item.author_is_creator AS "AuthorIsCreator",
                item.is_owned_by_viewer AS "IsOwnedByViewer",
                item.can_edit AS "CanEdit",
                item.can_delete AS "CanDelete",
                item.like_count AS "LikeCount",
                item.is_liked_by_viewer AS "IsLikedByViewer",
                item.can_like AS "CanLike",
                0 AS "ReplyCount"
            FROM target
            LEFT JOIN LATERAL
            (
                SELECT
                    reply.id,
                    reply.parent_comment_id,
                    reply.body,
                    reply.is_spoiler,
                    reply.deletion_kind,
                    reply.created_at,
                    reply.updated_at,
                    reply.edited_at,
                    reply.deleted_at,
                    reply.version,
                    CASE
                        WHEN author.id IS NOT NULL
                            AND author.status = 'Active'
                            AND author.deleted_at IS NULL
                            AND author_profile.moderation_visibility = 'Visible'
                            THEN author_profile.display_name
                        ELSE 'NovelVerse member'
                    END AS author_display_name,
                    CASE
                        WHEN author.id IS NOT NULL
                            AND author.status = 'Active'
                            AND author.deleted_at IS NULL
                            AND author_profile.moderation_visibility = 'Visible'
                            THEN author_profile.creator_slug
                        ELSE NULL
                    END AS author_creator_slug,
                    CASE
                        WHEN author.id IS NOT NULL
                            AND author.status = 'Active'
                            AND author.deleted_at IS NULL
                            AND author_profile.moderation_visibility = 'Visible'
                            THEN reply.author_user_id = target.target_creator_user_id
                        ELSE FALSE
                    END AS author_is_creator,
                    {hasViewer} AND reply.author_user_id = {viewerId} AS is_owned_by_viewer,
                    {hasViewer} AND reply.author_user_id = {viewerId}
                        AND author.status = 'Active'
                        AND author.deleted_at IS NULL
                        AND author_profile.id IS NOT NULL
                        AND target.root_is_active AS can_edit,
                    {hasViewer} AND reply.author_user_id = {viewerId}
                        AND author.status = 'Active'
                        AND author.deleted_at IS NULL
                        AND author_profile.id IS NOT NULL AS can_delete,
                    (SELECT count(*)::integer FROM comment_likes AS relationship
                     WHERE relationship.comment_id = reply.id) AS like_count,
                    {hasViewer} AND EXISTS
                        (SELECT 1 FROM comment_likes AS relationship
                         WHERE relationship.comment_id = reply.id AND relationship.user_id = {viewerId})
                        AS is_liked_by_viewer,
                    {hasViewer} AND reply.author_user_id <> {viewerId} AND EXISTS
                        (SELECT 1 FROM users AS viewer
                         INNER JOIN user_profiles AS viewer_profile ON viewer_profile.user_id = viewer.id
                         WHERE viewer.id = {viewerId} AND viewer.status = 'Active' AND viewer.deleted_at IS NULL)
                        AS can_like
                FROM
                (
                    SELECT reply.*
                    FROM comments AS reply
                    WHERE reply.thread_id = target.thread_id
                        AND reply.parent_comment_id = target.root_id
                        AND reply.deletion_kind = 'None'
                        AND reply.moderation_visibility = 'Visible'
                        AND ({hasCursor} = FALSE OR
                            (reply.created_at, reply.id) > ({cursorCreatedAt}, {cursorId}))
                    ORDER BY reply.created_at ASC, reply.id ASC
                    LIMIT {take}
                ) AS reply
                LEFT JOIN users AS author ON author.id = reply.author_user_id
                LEFT JOIN user_profiles AS author_profile
                    ON author_profile.user_id = reply.author_user_id
            ) AS item ON TRUE
            ORDER BY item.created_at ASC NULLS LAST, item.id ASC NULLS LAST
            """).ToArrayAsync(cancellationToken);

        return MapPage(rows);
    }

    public async Task<CreateCommentResult> CreateRootAsync(
        CommunityCreateCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Target is null)
            throw new ArgumentException("A root Comment requires a target.", nameof(command));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockActorAsync(command.ActorUserId, cancellationToken);
        var actor = await RequireActorAsync(command.ActorUserId, cancellationToken);
        var recipientCandidate = await ResolveTargetCreatorCandidateAsync(
            command.Target, cancellationToken);
        await notifications.LockUsersAsync(
            [command.ActorUserId, recipientCandidate], cancellationToken);
        var target = await LockTargetAsync(command.Target, cancellationToken);
        var threadId = await GetOrCreateThreadAsync(command.Target.Kind, target, command.Now, cancellationToken);
        var row = await UpsertCommentAsync(command with { Target = command.Target }, threadId, target, cancellationToken);
        var result = MapCreate(
            row, actor, target.TargetCreatorUserId, command.CommentId, command.RequestHash);
        var producerOutcome = result.IsReplay ? "source_replay" :
            command.ActorUserId == target.TargetCreatorUserId ? "self_suppressed" :
            recipientCandidate != target.TargetCreatorUserId ? "recipient_changed" :
            !await notifications.IsEligibleRecipientAsync(target.TargetCreatorUserId, cancellationToken)
                ? "recipient_ineligible"
                : "written";
        if (producerOutcome == "written")
        {
            var context = await notifications.GetCommentContextAsync(
                result.Comment.Id, cancellationToken)
                ?? throw new InvalidOperationException("Committed Comment Notification context is unavailable.");
            var write = await notifications.AddAsync(
                new CreatorContentCommentNotificationEvent(
                    command.Now,
                    command.ActorUserId,
                    ActorDisplaySnapshot(actor),
                    target.TargetCreatorUserId,
                    result.Comment.Id,
                    new CommentNotificationPayload(context.TargetTitle, context.Route(result.Comment.Id))),
                cancellationToken);
            producerOutcome = write.Inserted ? "written" : "duplicate_intent";
            await db.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        telemetry.RecordProducer(NotificationEventType.CreatorContentCommentCreated, producerOutcome);
        return result;
    }

    public async Task<CreateCommentResult> CreateReplyAsync(
        CommunityCreateCommand command,
        CancellationToken cancellationToken)
    {
        if (command.ParentCommentId is null)
            throw new ArgumentException("A Reply requires a root Comment.", nameof(command));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockActorAsync(command.ActorUserId, cancellationToken);
        var actor = await RequireActorAsync(command.ActorUserId, cancellationToken);
        var recipientCandidate = await notifications.ResolveCommentAuthorCandidateAsync(
            command.ParentCommentId.Value, requireRoot: true, cancellationToken);
        await notifications.LockUsersAsync(
            [command.ActorUserId, recipientCandidate], cancellationToken);
        var row = await UpsertReplyAsync(command, cancellationToken);
        if (row.Status == "NOT_FOUND")
            throw Missing();
        var result = MapCreate(
            row, actor, row.TargetCreatorUserId, command.CommentId, command.RequestHash);
        var producerOutcome = result.IsReplay ? "source_replay" :
            recipientCandidate is null ? "recipient_unavailable" :
            recipientCandidate == command.ActorUserId ? "self_suppressed" :
            !await notifications.IsEligibleRecipientAsync(recipientCandidate.Value, cancellationToken)
                ? "recipient_ineligible"
                : "written";
        if (producerOutcome == "written" && recipientCandidate is { } recipientUserId)
        {
            var context = await notifications.GetCommentContextAsync(
                command.ParentCommentId.Value, cancellationToken);
            if (context?.AuthorUserId != recipientUserId || context.ParentCommentId is not null)
                throw new InvalidOperationException("Committed Reply Notification context changed concurrently.");
            var write = await notifications.AddAsync(
                new ReplyCreatedNotificationEvent(
                    command.Now,
                    command.ActorUserId,
                    ActorDisplaySnapshot(actor),
                    recipientUserId,
                    result.Comment.Id,
                    new CommentNotificationPayload(context.TargetTitle, context.Route(result.Comment.Id))),
                cancellationToken);
            producerOutcome = write.Inserted ? "written" : "duplicate_intent";
            await db.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        telemetry.RecordProducer(NotificationEventType.CommentReplyCreated, producerOutcome);
        return result;
    }

    public async Task<CommentResponse> EditAsync(
        CommunityEditCommand command,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockActorAsync(command.ActorUserId, cancellationToken);
        var actor = await RequireActorAsync(command.ActorUserId, cancellationToken);
        var row = await MutateEditAsync(command, cancellationToken)
            ?? throw Missing();
        if (row.Status == "STALE")
            throw new ConflictException("The Comment was changed by another operation.");
        var response = MapMutation(row, actor);
        await transaction.CommitAsync(cancellationToken);
        return response;
    }

    public async Task DeleteAsync(
        CommunityDeleteCommand command,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockActorAndCommentInteractionAsync(
            command.ActorUserId, command.CommentId, cancellationToken);
        _ = await RequireActorAsync(command.ActorUserId, cancellationToken);
        var row = await MutateDeleteAsync(command, cancellationToken)
            ?? throw Missing();
        if (row.Status == "STALE")
            throw new ConflictException("The Comment was changed by another operation.");
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<ReadRow[]> QueryStoryRootsAsync(
        CommunityTargetIdentity target,
        Guid? viewerUserId,
        CommentSort sort,
        CommentCursorPosition? position,
        int take,
        CancellationToken cancellationToken)
    {
        var sql = BuildRootQuerySql(
            """
            FROM stories AS story
            INNER JOIN user_profiles AS creator_profile ON creator_profile.user_id = story.creator_user_id
            LEFT JOIN community_threads AS thread ON thread.story_id = story.id
            WHERE creator_profile.creator_slug = {0}
                AND story.slug = {1}
                AND story.status = 'Published'
                AND story.visibility = 'Public'
                AND story.deleted_at IS NULL
                AND story.moderation_visibility = 'Visible'
            """,
            "'STORY'::text",
            "NULL::text",
            sort,
            2, 3, 4, 5, 6, 7);
        return await db.Database.SqlQueryRaw<ReadRow>(sql,
                target.CreatorSlug,
                target.StorySlug,
                viewerUserId.HasValue,
                viewerUserId ?? Guid.Empty,
                position is not null,
                position?.CreatedAt ?? DateTimeOffset.UnixEpoch,
                position?.Id ?? Guid.Empty,
                take)
            .ToArrayAsync(cancellationToken);
    }

    private async Task<ReadRow[]> QueryEpisodeRootsAsync(
        CommunityTargetIdentity target,
        Guid? viewerUserId,
        CommentSort sort,
        CommentCursorPosition? position,
        int take,
        CancellationToken cancellationToken)
    {
        var sql = BuildRootQuerySql(
            """
            FROM episodes AS episode
            INNER JOIN stories AS story ON story.id = episode.story_id
            INNER JOIN user_profiles AS creator_profile ON creator_profile.user_id = story.creator_user_id
            LEFT JOIN community_threads AS thread ON thread.episode_id = episode.id
            WHERE creator_profile.creator_slug = {0}
                AND story.slug = {1}
                AND episode.slug = {2}
                AND story.status = 'Published'
                AND story.visibility = 'Public'
                AND story.deleted_at IS NULL
                AND story.moderation_visibility = 'Visible'
                AND episode.status = 'Published'
                AND episode.visibility IN ('Public', 'Unlisted')
                AND episode.deleted_at IS NULL
                AND episode.moderation_visibility = 'Visible'
            """,
            "'EPISODE'::text",
            "episode.slug",
            sort,
            3, 4, 5, 6, 7, 8);
        return await db.Database.SqlQueryRaw<ReadRow>(sql,
                target.CreatorSlug,
                target.StorySlug,
                target.EpisodeSlug!,
                viewerUserId.HasValue,
                viewerUserId ?? Guid.Empty,
                position is not null,
                position?.CreatedAt ?? DateTimeOffset.UnixEpoch,
                position?.Id ?? Guid.Empty,
                take)
            .ToArrayAsync(cancellationToken);
    }

    private static string BuildRootQuerySql(
        string targetFromAndWhere,
        string targetKindSql,
        string episodeSlugSql,
        CommentSort sort,
        int hasViewerParameter,
        int viewerParameter,
        int hasCursorParameter,
        int cursorCreatedAtParameter,
        int cursorIdParameter,
        int takeParameter)
    {
        var direction = sort == CommentSort.Oldest ? "ASC" : "DESC";
        var comparison = sort == CommentSort.Oldest ? ">" : "<";
        var sql = $"""
            WITH target AS MATERIALIZED
            (
                SELECT thread.id AS thread_id, {targetKindSql} AS target_kind,
                    creator_profile.creator_slug, story.slug AS story_slug,
                    {episodeSlugSql} AS episode_slug, story.creator_user_id AS target_creator_user_id
                {targetFromAndWhere}
                LIMIT 1
            )
            SELECT target.target_kind AS "TargetKind", target.creator_slug AS "CreatorSlug",
                target.story_slug AS "StorySlug", target.episode_slug AS "EpisodeSlug",
                item.id AS "CommentId", item.parent_comment_id AS "ParentCommentId",
                item.body AS "Body", item.is_spoiler AS "IsSpoiler",
                item.deletion_kind AS "DeletionKind", item.created_at AS "CreatedAt",
                item.updated_at AS "UpdatedAt", item.edited_at AS "EditedAt",
                item.deleted_at AS "DeletedAt", item.version AS "Version",
                item.author_display_name AS "AuthorDisplayName",
                item.author_creator_slug AS "AuthorCreatorSlug",
                item.author_is_creator AS "AuthorIsCreator",
                item.is_owned_by_viewer AS "IsOwnedByViewer",
                item.can_edit AS "CanEdit", item.can_delete AS "CanDelete",
                item.like_count AS "LikeCount", item.is_liked_by_viewer AS "IsLikedByViewer",
                item.can_like AS "CanLike",
                item.reply_count AS "ReplyCount"
            FROM target
            LEFT JOIN LATERAL
            (
                SELECT root.id, root.parent_comment_id,
                    CASE WHEN root.deletion_kind = 'None' THEN root.body ELSE NULL END AS body,
                    CASE WHEN root.deletion_kind = 'None' THEN root.is_spoiler ELSE FALSE END AS is_spoiler,
                    root.deletion_kind, root.created_at, root.updated_at, root.edited_at,
                    root.deleted_at, root.version,
                    CASE WHEN root.deletion_kind <> 'None' THEN NULL
                         WHEN author.id IS NOT NULL AND author.status = 'Active'
                              AND author.deleted_at IS NULL AND author_profile.moderation_visibility = 'Visible'
                         THEN author_profile.display_name ELSE 'NovelVerse member' END AS author_display_name,
                    CASE WHEN root.deletion_kind = 'None' AND author.id IS NOT NULL
                              AND author.status = 'Active' AND author.deleted_at IS NULL
                              AND author_profile.moderation_visibility = 'Visible'
                         THEN author_profile.creator_slug ELSE NULL END AS author_creator_slug,
                    CASE WHEN root.deletion_kind = 'None' AND author.id IS NOT NULL
                              AND author.status = 'Active' AND author.deleted_at IS NULL
                              AND author_profile.moderation_visibility = 'Visible'
                         THEN root.author_user_id = target.target_creator_user_id ELSE FALSE END AS author_is_creator,
                    __HAS_VIEWER__ AND root.deletion_kind = 'None'
                        AND root.author_user_id = __VIEWER_ID__ AS is_owned_by_viewer,
                    __HAS_VIEWER__ AND root.deletion_kind = 'None'
                        AND root.author_user_id = __VIEWER_ID__
                        AND author.status = 'Active'
                        AND author.deleted_at IS NULL
                        AND author_profile.id IS NOT NULL AS can_edit,
                    __HAS_VIEWER__ AND root.deletion_kind = 'None'
                        AND root.author_user_id = __VIEWER_ID__
                        AND author.status = 'Active'
                        AND author.deleted_at IS NULL
                        AND author_profile.id IS NOT NULL AS can_delete,
                    CASE WHEN root.deletion_kind = 'None' THEN
                        (SELECT count(*)::integer FROM comment_likes AS relationship
                         WHERE relationship.comment_id = root.id) ELSE 0 END AS like_count,
                    __HAS_VIEWER__ AND root.deletion_kind = 'None' AND EXISTS
                        (SELECT 1 FROM comment_likes AS relationship
                         WHERE relationship.comment_id = root.id AND relationship.user_id = __VIEWER_ID__)
                        AS is_liked_by_viewer,
                    __HAS_VIEWER__ AND root.deletion_kind = 'None'
                        AND root.author_user_id <> __VIEWER_ID__ AND EXISTS
                        (SELECT 1 FROM users AS viewer
                         INNER JOIN user_profiles AS viewer_profile ON viewer_profile.user_id = viewer.id
                         WHERE viewer.id = __VIEWER_ID__ AND viewer.status = 'Active' AND viewer.deleted_at IS NULL)
                        AS can_like,
                    (SELECT count(*)::integer FROM comments AS reply
                     WHERE reply.thread_id = root.thread_id AND reply.parent_comment_id = root.id
                       AND reply.deletion_kind = 'None' AND reply.moderation_visibility = 'Visible') AS reply_count
                FROM
                (
                    SELECT root.*
                    FROM comments AS root
                    WHERE root.thread_id = target.thread_id AND root.parent_comment_id IS NULL
                      AND root.moderation_visibility = 'Visible'
                      AND (root.deletion_kind = 'None' OR EXISTS
                          (SELECT 1 FROM comments AS visible_reply
                           WHERE visible_reply.thread_id = root.thread_id
                             AND visible_reply.parent_comment_id = root.id
                             AND visible_reply.deletion_kind = 'None'
                             AND visible_reply.moderation_visibility = 'Visible'))
                      AND (__HAS_CURSOR__ = FALSE OR
                           (root.created_at, root.id) {comparison} (__CURSOR_CREATED_AT__, __CURSOR_ID__))
                    ORDER BY root.created_at {direction}, root.id {direction}
                    LIMIT __TAKE__
                ) AS root
                LEFT JOIN users AS author ON author.id = root.author_user_id
                LEFT JOIN user_profiles AS author_profile ON author_profile.user_id = root.author_user_id
            ) AS item ON TRUE
            ORDER BY item.created_at {direction} NULLS LAST, item.id {direction} NULLS LAST
            """;
        return sql
            .Replace("__HAS_VIEWER__", $"{{{hasViewerParameter}}}", StringComparison.Ordinal)
            .Replace("__VIEWER_ID__", $"{{{viewerParameter}}}", StringComparison.Ordinal)
            .Replace("__HAS_CURSOR__", $"{{{hasCursorParameter}}}", StringComparison.Ordinal)
            .Replace("__CURSOR_CREATED_AT__", $"{{{cursorCreatedAtParameter}}}", StringComparison.Ordinal)
            .Replace("__CURSOR_ID__", $"{{{cursorIdParameter}}}", StringComparison.Ordinal)
            .Replace("__TAKE__", $"{{{takeParameter}}}", StringComparison.Ordinal);
    }

    private async Task LockActorAsync(Guid actorUserId, CancellationToken cancellationToken) =>
        _ = await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"community-actor:{actorUserId:D}"}, 0))",
            cancellationToken);

    private async Task LockActorAndCommentInteractionAsync(
        Guid actorUserId,
        Guid commentId,
        CancellationToken cancellationToken) =>
        _ = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            WITH actor_lock AS MATERIALIZED
            (
                SELECT pg_advisory_xact_lock(hashtextextended({$"community-actor:{actorUserId:D}"}, 0)) AS locked
            )
            SELECT pg_advisory_xact_lock(hashtextextended({$"community-comment:{commentId:D}"}, 0))
            FROM actor_lock
            """,
            cancellationToken);

    private async Task<ActorRow> RequireActorAsync(Guid actorUserId, CancellationToken cancellationToken)
    {
        var actor = await db.Database.SqlQuery<ActorRow>($"""
            SELECT
                user_account.id AS "UserId",
                user_account.status AS "Status",
                user_account.deleted_at AS "DeletedAt",
                profile.id AS "ProfileId",
                profile.display_name AS "DisplayName",
                profile.creator_slug AS "CreatorSlug",
                profile.moderation_visibility AS "ProfileVisibility"
            FROM users AS user_account
            LEFT JOIN user_profiles AS profile ON profile.user_id = user_account.id
            WHERE user_account.id = {actorUserId}
            LIMIT 1
            """).SingleOrDefaultAsync(cancellationToken);

        if (actor is null || actor.DeletedAt is not null || actor.Status == "Deleted")
            throw new UnauthorizedAccessException("The authenticated account is unavailable.");
        if (actor.Status != "Active")
            throw new ForbiddenException("An ACTIVE account with accepted legal terms is required.");
        if (actor.ProfileId is null)
            throw new ForbiddenException("A complete user profile is required.");
        return actor;
    }

    private async Task<Guid?> ResolveTargetCreatorCandidateAsync(
        CommunityTargetIdentity target,
        CancellationToken cancellationToken)
    {
        if (target.Kind == CommunityTargetKind.Story)
        {
            return await db.Stories.AsNoTracking()
                .Where(story => story.Slug == target.StorySlug &&
                                story.CreatorUserId == db.UserProfiles
                                    .Where(profile => profile.CreatorSlug == target.CreatorSlug)
                                    .Select(profile => profile.UserId)
                                    .FirstOrDefault())
                .Select(story => (Guid?)story.CreatorUserId)
                .SingleOrDefaultAsync(cancellationToken);
        }

        return await db.Episodes.AsNoTracking()
            .Where(episode => episode.Slug == target.EpisodeSlug &&
                              episode.Story.Slug == target.StorySlug &&
                              episode.Story.CreatorUserId == db.UserProfiles
                                  .Where(profile => profile.CreatorSlug == target.CreatorSlug)
                                  .Select(profile => profile.UserId)
                                  .FirstOrDefault())
            .Select(episode => (Guid?)episode.Story.CreatorUserId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static string? ActorDisplaySnapshot(ActorRow actor) =>
        actor.ProfileVisibility == "Visible" ? actor.DisplayName : null;

    private async Task<TargetLockRow> LockTargetAsync(
        CommunityTargetIdentity target,
        CancellationToken cancellationToken)
    {
        TargetLockRow? row;
        if (target.Kind == CommunityTargetKind.Story)
        {
            row = await db.Database.SqlQuery<TargetLockRow>($"""
                SELECT
                    story.id AS "TargetId",
                    story.creator_user_id AS "TargetCreatorUserId",
                    thread.id AS "ThreadId"
                FROM stories AS story
                INNER JOIN user_profiles AS profile ON profile.user_id = story.creator_user_id
                LEFT JOIN community_threads AS thread ON thread.story_id = story.id
                WHERE profile.creator_slug = {target.CreatorSlug}
                    AND story.slug = {target.StorySlug}
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                FOR UPDATE OF story
                """).SingleOrDefaultAsync(cancellationToken);
        }
        else
        {
            row = await db.Database.SqlQuery<TargetLockRow>($"""
                SELECT
                    episode.id AS "TargetId",
                    story.creator_user_id AS "TargetCreatorUserId",
                    thread.id AS "ThreadId"
                FROM episodes AS episode
                INNER JOIN stories AS story ON story.id = episode.story_id
                INNER JOIN user_profiles AS profile ON profile.user_id = story.creator_user_id
                LEFT JOIN community_threads AS thread ON thread.episode_id = episode.id
                WHERE profile.creator_slug = {target.CreatorSlug}
                    AND story.slug = {target.StorySlug}
                    AND episode.slug = {target.EpisodeSlug}
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                    AND episode.status = 'Published'
                    AND episode.visibility IN ('Public', 'Unlisted')
                    AND episode.deleted_at IS NULL
                    AND episode.moderation_visibility = 'Visible'
                FOR UPDATE OF story, episode
                """).SingleOrDefaultAsync(cancellationToken);
        }
        return row ?? throw Missing();
    }

    private async Task<Guid> GetOrCreateThreadAsync(
        CommunityTargetKind kind,
        TargetLockRow target,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (target.ThreadId is not null)
            return target.ThreadId.Value;
        var newId = Guid.NewGuid();
        var rows = kind == CommunityTargetKind.Story
            ? await db.Database.SqlQuery<Guid>($"""
                INSERT INTO community_threads (id, story_id, episode_id, created_at)
                VALUES ({newId}, {target.TargetId}, NULL, {now})
                ON CONFLICT (story_id) WHERE story_id IS NOT NULL
                DO UPDATE SET created_at = community_threads.created_at
                RETURNING id AS "Value"
                """).ToArrayAsync(cancellationToken)
            : await db.Database.SqlQuery<Guid>($"""
                INSERT INTO community_threads (id, story_id, episode_id, created_at)
                VALUES ({newId}, NULL, {target.TargetId}, {now})
                ON CONFLICT (episode_id) WHERE episode_id IS NOT NULL
                DO UPDATE SET created_at = community_threads.created_at
                RETURNING id AS "Value"
                """).ToArrayAsync(cancellationToken);
        return rows.Single();
    }

    private async Task<CreateRow> UpsertCommentAsync(
        CommunityCreateCommand command,
        Guid threadId,
        TargetLockRow target,
        CancellationToken cancellationToken)
    {
        var duplicateSince = command.Now.AddSeconds(-30);
        var rows = await db.Database.SqlQuery<CreateRow>($"""
            WITH key_existing AS MATERIALIZED
            (
                SELECT id
                FROM comments
                WHERE author_user_id = {command.ActorUserId}
                    AND creation_idempotency_key_hash = {command.IdempotencyKeyHash}
                FOR UPDATE
            ),
            duplicate AS MATERIALIZED
            (
                SELECT id
                FROM comments
                WHERE NOT EXISTS (SELECT 1 FROM key_existing)
                    AND author_user_id = {command.ActorUserId}
                    AND thread_id = {threadId}
                    AND parent_comment_id IS NULL
                    AND creation_request_hash = {command.RequestHash}
                    AND created_at >= {duplicateSince}
                    AND deletion_kind = 'None'
                ORDER BY created_at DESC
                LIMIT 1
            ),
            upserted AS
            (
                INSERT INTO comments
                (
                    id, thread_id, parent_comment_id, author_user_id, body,
                    is_spoiler, deletion_kind, moderation_visibility,
                    created_at, updated_at, edited_at, deleted_at,
                    moderation_updated_at, moderated_by_user_id, version,
                    creation_idempotency_key_hash, creation_request_hash
                )
                SELECT
                    {command.CommentId}, {threadId}, NULL, {command.ActorUserId}, {command.Body},
                    {command.IsSpoiler}, 'None', 'Visible',
                    {command.Now}, {command.Now}, NULL, NULL, NULL, NULL, 0,
                    {command.IdempotencyKeyHash}, {command.RequestHash}
                WHERE NOT EXISTS (SELECT 1 FROM duplicate)
                ON CONFLICT (author_user_id, creation_idempotency_key_hash)
                    WHERE author_user_id IS NOT NULL
                DO UPDATE SET creation_idempotency_key_hash = comments.creation_idempotency_key_hash
                RETURNING *
            )
            SELECT
                'OK'::text AS "Status",
                upserted.id AS "CommentId",
                upserted.parent_comment_id AS "ParentCommentId",
                upserted.body AS "Body",
                upserted.is_spoiler AS "IsSpoiler",
                upserted.deletion_kind AS "DeletionKind",
                upserted.moderation_visibility AS "ModerationVisibility",
                upserted.created_at AS "CreatedAt",
                upserted.updated_at AS "UpdatedAt",
                upserted.edited_at AS "EditedAt",
                upserted.deleted_at AS "DeletedAt",
                upserted.version AS "Version",
                upserted.creation_request_hash AS "RequestHash",
                {target.TargetCreatorUserId} AS "TargetCreatorUserId",
                (
                    SELECT count(*)::integer FROM comments AS reply
                    WHERE reply.thread_id = upserted.thread_id
                        AND reply.parent_comment_id = upserted.id
                        AND reply.deletion_kind = 'None'
                        AND reply.moderation_visibility = 'Visible'
                ) AS "ReplyCount",
                (SELECT count(*)::integer FROM comment_likes AS relationship
                 WHERE relationship.comment_id = upserted.id) AS "LikeCount"
            FROM upserted
            UNION ALL
            SELECT
                'DUPLICATE', NULL, NULL, NULL, NULL, NULL, NULL,
                NULL, NULL, NULL, NULL, NULL, NULL,
                {target.TargetCreatorUserId}, 0, 0
            FROM duplicate
            LIMIT 1
            """).ToArrayAsync(cancellationToken);
        return rows.Single();
    }

    private async Task<CreateRow> UpsertReplyAsync(
        CommunityCreateCommand command,
        CancellationToken cancellationToken)
    {
        var duplicateSince = command.Now.AddSeconds(-30);
        var rows = await db.Database.SqlQuery<CreateRow>($"""
            WITH story_target AS MATERIALIZED
            (
                SELECT root.id AS root_id, root.thread_id, story.creator_user_id
                FROM comments AS root
                INNER JOIN community_threads AS thread ON thread.id = root.thread_id
                INNER JOIN stories AS story ON story.id = thread.story_id
                WHERE root.id = {command.ParentCommentId}
                    AND root.parent_comment_id IS NULL
                    AND root.deletion_kind = 'None'
                    AND root.moderation_visibility = 'Visible'
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                FOR UPDATE OF root, story
            ),
            episode_target AS MATERIALIZED
            (
                SELECT root.id AS root_id, root.thread_id, story.creator_user_id
                FROM comments AS root
                INNER JOIN community_threads AS thread ON thread.id = root.thread_id
                INNER JOIN episodes AS episode ON episode.id = thread.episode_id
                INNER JOIN stories AS story ON story.id = episode.story_id
                WHERE root.id = {command.ParentCommentId}
                    AND root.parent_comment_id IS NULL
                    AND root.deletion_kind = 'None'
                    AND root.moderation_visibility = 'Visible'
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                    AND episode.status = 'Published'
                    AND episode.visibility IN ('Public', 'Unlisted')
                    AND episode.deleted_at IS NULL
                    AND episode.moderation_visibility = 'Visible'
                FOR UPDATE OF root, story, episode
            ),
            target AS MATERIALIZED
            (
                SELECT * FROM story_target
                UNION ALL
                SELECT * FROM episode_target
            ),
            key_existing AS MATERIALIZED
            (
                SELECT id
                FROM comments
                WHERE author_user_id = {command.ActorUserId}
                    AND creation_idempotency_key_hash = {command.IdempotencyKeyHash}
                FOR UPDATE
            ),
            duplicate AS MATERIALIZED
            (
                SELECT comment.id
                FROM comments AS comment
                INNER JOIN target ON target.thread_id = comment.thread_id
                WHERE NOT EXISTS (SELECT 1 FROM key_existing)
                    AND comment.author_user_id = {command.ActorUserId}
                    AND comment.parent_comment_id = target.root_id
                    AND comment.creation_request_hash = {command.RequestHash}
                    AND comment.created_at >= {duplicateSince}
                    AND comment.deletion_kind = 'None'
                ORDER BY comment.created_at DESC
                LIMIT 1
            ),
            upserted AS
            (
                INSERT INTO comments
                (
                    id, thread_id, parent_comment_id, author_user_id, body,
                    is_spoiler, deletion_kind, moderation_visibility,
                    created_at, updated_at, edited_at, deleted_at,
                    moderation_updated_at, moderated_by_user_id, version,
                    creation_idempotency_key_hash, creation_request_hash
                )
                SELECT
                    {command.CommentId}, target.thread_id, target.root_id,
                    {command.ActorUserId}, {command.Body}, {command.IsSpoiler},
                    'None', 'Visible', {command.Now}, {command.Now},
                    NULL, NULL, NULL, NULL, 0,
                    {command.IdempotencyKeyHash}, {command.RequestHash}
                FROM target
                WHERE NOT EXISTS (SELECT 1 FROM duplicate)
                ON CONFLICT (author_user_id, creation_idempotency_key_hash)
                    WHERE author_user_id IS NOT NULL
                DO UPDATE SET creation_idempotency_key_hash = comments.creation_idempotency_key_hash
                RETURNING *
            )
            SELECT
                'OK'::text AS "Status",
                upserted.id AS "CommentId",
                upserted.parent_comment_id AS "ParentCommentId",
                upserted.body AS "Body",
                upserted.is_spoiler AS "IsSpoiler",
                upserted.deletion_kind AS "DeletionKind",
                upserted.moderation_visibility AS "ModerationVisibility",
                upserted.created_at AS "CreatedAt",
                upserted.updated_at AS "UpdatedAt",
                upserted.edited_at AS "EditedAt",
                upserted.deleted_at AS "DeletedAt",
                upserted.version AS "Version",
                upserted.creation_request_hash AS "RequestHash",
                target.creator_user_id AS "TargetCreatorUserId",
                0 AS "ReplyCount",
                (SELECT count(*)::integer FROM comment_likes AS relationship
                 WHERE relationship.comment_id = upserted.id) AS "LikeCount"
            FROM upserted
            CROSS JOIN target
            UNION ALL
            SELECT
                'DUPLICATE', NULL, NULL, NULL, NULL, NULL, NULL,
                NULL, NULL, NULL, NULL, NULL, NULL,
                target.creator_user_id, 0, 0
            FROM duplicate CROSS JOIN target
            UNION ALL
            SELECT
                'NOT_FOUND', NULL, NULL, NULL, NULL, NULL, NULL,
                NULL, NULL, NULL, NULL, NULL, NULL, NULL, 0, 0
            WHERE NOT EXISTS (SELECT 1 FROM target)
            LIMIT 1
            """).ToArrayAsync(cancellationToken);
        return rows.Single();
    }

    private async Task<MutationRow?> MutateEditAsync(
        CommunityEditCommand command,
        CancellationToken cancellationToken)
    {
        var sql = MutationTargetSql() +
            """
            ,
            updated AS
            (
                UPDATE comments AS comment
                SET body = {3},
                    is_spoiler = {4},
                    edited_at = COALESCE(comment.edited_at, {5}),
                    updated_at = {5},
                    version = comment.version + 1
                FROM locked
                WHERE comment.id = locked.id
                    AND locked.version = {6}
                    AND (locked.body IS DISTINCT FROM {3}
                        OR locked.is_spoiler IS DISTINCT FROM {4})
                RETURNING comment.*
            ),
            result AS
            (
                SELECT 'OK'::text AS status, updated.* FROM updated
                UNION ALL
                SELECT 'OK'::text, current_comment.*
                FROM locked
                INNER JOIN comments AS current_comment ON current_comment.id = locked.id
                WHERE locked.version = {6}
                    AND NOT EXISTS (SELECT 1 FROM updated)
                UNION ALL
                SELECT 'STALE'::text, current_comment.*
                FROM locked
                INNER JOIN comments AS current_comment ON current_comment.id = locked.id
                WHERE locked.version <> {6}
            )
            SELECT
                result.status AS "Status",
                result.id AS "CommentId",
                result.parent_comment_id AS "ParentCommentId",
                result.body AS "Body",
                result.is_spoiler AS "IsSpoiler",
                result.deletion_kind AS "DeletionKind",
                result.created_at AS "CreatedAt",
                result.updated_at AS "UpdatedAt",
                result.edited_at AS "EditedAt",
                result.deleted_at AS "DeletedAt",
                result.version AS "Version",
                locked.target_creator_user_id AS "TargetCreatorUserId",
                (
                    SELECT count(*)::integer FROM comments AS reply
                    WHERE reply.thread_id = result.thread_id
                        AND reply.parent_comment_id = result.id
                        AND reply.deletion_kind = 'None'
                        AND reply.moderation_visibility = 'Visible'
                ) AS "ReplyCount",
                (SELECT count(*)::integer FROM comment_likes AS relationship
                 WHERE relationship.comment_id = result.id) AS "LikeCount"
            FROM result
            INNER JOIN locked ON locked.id = result.id
            LIMIT 1
            """;
        var rows = await db.Database.SqlQueryRaw<MutationRow>(sql,
                command.CommentId,
                command.ActorUserId,
                true,
                command.Body,
                command.IsSpoiler,
                command.Now,
                command.ExpectedVersion)
            .ToArrayAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    private async Task<MutationStatusRow?> MutateDeleteAsync(
        CommunityDeleteCommand command,
        CancellationToken cancellationToken)
    {
        var sql = MutationTargetSql() +
            """
            ,
            changed AS
            (
                DELETE FROM comment_likes AS relationship
                USING locked
                WHERE relationship.comment_id = locked.id
                    AND locked.deletion_kind = 'None'
                    AND locked.version = {4}
                RETURNING relationship.id
            ),
            deleted AS
            (
                UPDATE comments AS comment
                SET body = NULL,
                    is_spoiler = FALSE,
                    deletion_kind = 'Author',
                    deleted_at = {3},
                    updated_at = {3},
                    version = comment.version + 1
                FROM locked
                WHERE comment.id = locked.id
                    AND locked.deletion_kind = 'None'
                    AND locked.version = {4}
                    AND (SELECT count(*) FROM changed) >= 0
                RETURNING comment.id
            )
            SELECT CASE
                WHEN locked.deletion_kind = 'Author' THEN 'OK'
                WHEN EXISTS (SELECT 1 FROM deleted) THEN 'OK'
                ELSE 'STALE'
            END AS "Status"
            FROM locked
            LIMIT 1
            """;
        var rows = await db.Database.SqlQueryRaw<MutationStatusRow>(sql,
                command.CommentId,
                command.ActorUserId,
                false,
                command.Now,
                command.ExpectedVersion)
            .ToArrayAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    private static string MutationTargetSql() => """
            WITH story_target AS MATERIALIZED
            (
                SELECT
                    comment.id,
                    comment.thread_id,
                    comment.parent_comment_id,
                    comment.body,
                    comment.is_spoiler,
                    comment.deletion_kind,
                    comment.created_at,
                    comment.updated_at,
                    comment.edited_at,
                    comment.deleted_at,
                    comment.version,
                    story.creator_user_id AS target_creator_user_id
                FROM comments AS comment
                INNER JOIN community_threads AS thread ON thread.id = comment.thread_id
                INNER JOIN stories AS story ON story.id = thread.story_id
                WHERE comment.id = {0}
                    AND comment.author_user_id = {1}
                    AND comment.moderation_visibility = 'Visible'
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                    AND ({2} = FALSE
                        OR comment.parent_comment_id IS NULL
                        OR EXISTS
                        (
                            SELECT 1 FROM comments AS parent
                            WHERE parent.id = comment.parent_comment_id
                                AND parent.thread_id = comment.thread_id
                                AND parent.parent_comment_id IS NULL
                                AND parent.deletion_kind = 'None'
                                AND parent.moderation_visibility = 'Visible'
                        ))
                FOR UPDATE OF comment, story
            ),
            episode_target AS MATERIALIZED
            (
                SELECT
                    comment.id,
                    comment.thread_id,
                    comment.parent_comment_id,
                    comment.body,
                    comment.is_spoiler,
                    comment.deletion_kind,
                    comment.created_at,
                    comment.updated_at,
                    comment.edited_at,
                    comment.deleted_at,
                    comment.version,
                    story.creator_user_id AS target_creator_user_id
                FROM comments AS comment
                INNER JOIN community_threads AS thread ON thread.id = comment.thread_id
                INNER JOIN episodes AS episode ON episode.id = thread.episode_id
                INNER JOIN stories AS story ON story.id = episode.story_id
                WHERE comment.id = {0}
                    AND comment.author_user_id = {1}
                    AND comment.moderation_visibility = 'Visible'
                    AND story.status = 'Published'
                    AND story.visibility = 'Public'
                    AND story.deleted_at IS NULL
                    AND story.moderation_visibility = 'Visible'
                    AND episode.status = 'Published'
                    AND episode.visibility IN ('Public', 'Unlisted')
                    AND episode.deleted_at IS NULL
                    AND episode.moderation_visibility = 'Visible'
                    AND ({2} = FALSE
                        OR comment.parent_comment_id IS NULL
                        OR EXISTS
                        (
                            SELECT 1 FROM comments AS parent
                            WHERE parent.id = comment.parent_comment_id
                                AND parent.thread_id = comment.thread_id
                                AND parent.parent_comment_id IS NULL
                                AND parent.deletion_kind = 'None'
                                AND parent.moderation_visibility = 'Visible'
                        ))
                FOR UPDATE OF comment, story, episode
            ),
            locked AS MATERIALIZED
            (
                SELECT * FROM story_target
                UNION ALL
                SELECT * FROM episode_target
            )
            """;

    private static CreateCommentResult MapCreate(
        CreateRow row,
        ActorRow actor,
        Guid? targetCreatorUserId,
        Guid inputCommentId,
        byte[] expectedRequestHash)
    {
        if (row.Status == "DUPLICATE")
            throw new ConflictException("An identical Comment was submitted too recently.");
        if (row.Status != "OK" || row.CommentId is null || row.RequestHash is null)
            throw Missing();
        if (!row.RequestHash.AsSpan().SequenceEqual(expectedRequestHash))
            throw new ConflictException("Idempotency-Key was already used for a different request.");

        var isReplay = row.CommentId.Value != inputCommentId;
        if (row.ModerationVisibility != "Visible" ||
            (row.DeletionKind != "None" &&
             (row.ParentCommentId is not null || row.ReplyCount == 0)))
            throw Missing();

        var tombstone = row.DeletionKind != "None";
        var author = tombstone ? null : MapActor(actor, targetCreatorUserId);
        return new CreateCommentResult(
            new CommentResponse(
                row.CommentId.Value,
                row.ParentCommentId,
                tombstone ? null : row.Body,
                !tombstone && row.IsSpoiler == true,
                tombstone,
                author,
                row.CreatedAt!.Value,
                row.UpdatedAt!.Value,
                row.EditedAt,
                row.DeletedAt,
                !tombstone,
                !tombstone,
                !tombstone,
                tombstone ? null : Application.Features.Comment.Services.CommentEditTags.Format(
                    row.CommentId.Value, row.Version!.Value),
                tombstone ? 0 : row.LikeCount,
                false,
                false,
                row.ReplyCount),
            isReplay);
    }

    private static CommentResponse MapMutation(MutationRow row, ActorRow actor)
    {
        var tombstone = row.DeletionKind != "None";
        return new CommentResponse(
            row.CommentId,
            row.ParentCommentId,
            tombstone ? null : row.Body,
            !tombstone && row.IsSpoiler,
            tombstone,
            tombstone ? null : MapActor(actor, row.TargetCreatorUserId),
            row.CreatedAt,
            row.UpdatedAt,
            row.EditedAt,
            row.DeletedAt,
            !tombstone,
            !tombstone,
            !tombstone,
            tombstone ? null : Application.Features.Comment.Services.CommentEditTags.Format(
                row.CommentId, row.Version),
            tombstone ? 0 : row.LikeCount,
            false,
            false,
            row.ReplyCount);
    }

    private static CommentAuthorResponse MapActor(ActorRow actor, Guid? targetCreatorUserId)
    {
        var profileVisible = actor.ProfileVisibility == "Visible";
        return profileVisible
            ? new CommentAuthorResponse(
                actor.DisplayName ?? "NovelVerse member",
                actor.CreatorSlug,
                actor.UserId == targetCreatorUserId)
            : new CommentAuthorResponse("NovelVerse member", null, false);
    }

    private static CommunityPageData MapPage(IReadOnlyList<ReadRow> rows)
    {
        if (rows.Count == 0)
            throw Missing();
        var first = rows[0];
        var target = new CommunityTargetResponse(
            first.TargetKind,
            first.CreatorSlug,
            first.StorySlug,
            first.EpisodeSlug);
        var items = rows
            .Where(row => row.CommentId is not null)
            .Select(MapRead)
            .ToArray();
        return new CommunityPageData(target, items);
    }

    private static CommentResponse MapRead(ReadRow row)
    {
        var tombstone = row.DeletionKind != "None";
        var isOwnedByViewer = !tombstone && row.IsOwnedByViewer == true;
        var canEdit = isOwnedByViewer && row.CanEdit == true;
        var canDelete = isOwnedByViewer && row.CanDelete == true;
        CommentAuthorResponse? author = null;
        if (!tombstone)
        {
            author = new CommentAuthorResponse(
                row.AuthorDisplayName ?? "NovelVerse member",
                row.AuthorCreatorSlug,
                row.AuthorIsCreator == true);
        }

        return new CommentResponse(
            row.CommentId!.Value,
            row.ParentCommentId,
            tombstone ? null : row.Body,
            !tombstone && row.IsSpoiler == true,
            tombstone,
            author,
            row.CreatedAt!.Value,
            row.UpdatedAt!.Value,
            row.EditedAt,
            row.DeletedAt,
            isOwnedByViewer,
            canEdit,
            canDelete,
            canEdit || canDelete ? Application.Features.Comment.Services.CommentEditTags.Format(
                row.CommentId.Value, row.Version!.Value) : null,
            tombstone ? 0 : row.LikeCount ?? 0,
            !tombstone && row.IsLikedByViewer == true,
            !tombstone && row.CanLike == true,
            row.ReplyCount ?? 0);
    }

    private static NotFoundException Missing() => new("Community content was not found.");

    private sealed class ActorRow
    {
        public Guid UserId { get; set; }
        public required string Status { get; set; }
        public DateTimeOffset? DeletedAt { get; set; }
        public Guid? ProfileId { get; set; }
        public string? DisplayName { get; set; }
        public string? CreatorSlug { get; set; }
        public string? ProfileVisibility { get; set; }
    }

    private sealed class TargetLockRow
    {
        public Guid TargetId { get; set; }
        public Guid TargetCreatorUserId { get; set; }
        public Guid? ThreadId { get; set; }
    }

    private sealed class ReadRow
    {
        public required string TargetKind { get; set; }
        public required string CreatorSlug { get; set; }
        public required string StorySlug { get; set; }
        public string? EpisodeSlug { get; set; }
        public Guid? CommentId { get; set; }
        public Guid? ParentCommentId { get; set; }
        public string? Body { get; set; }
        public bool? IsSpoiler { get; set; }
        public string? DeletionKind { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
        public DateTimeOffset? EditedAt { get; set; }
        public DateTimeOffset? DeletedAt { get; set; }
        public int? Version { get; set; }
        public string? AuthorDisplayName { get; set; }
        public string? AuthorCreatorSlug { get; set; }
        public bool? AuthorIsCreator { get; set; }
        public bool? IsOwnedByViewer { get; set; }
        public bool? CanEdit { get; set; }
        public bool? CanDelete { get; set; }
        public int? LikeCount { get; set; }
        public bool? IsLikedByViewer { get; set; }
        public bool? CanLike { get; set; }
        public int? ReplyCount { get; set; }
    }

    private sealed class CreateRow
    {
        public required string Status { get; set; }
        public Guid? CommentId { get; set; }
        public Guid? ParentCommentId { get; set; }
        public string? Body { get; set; }
        public bool? IsSpoiler { get; set; }
        public string? DeletionKind { get; set; }
        public string? ModerationVisibility { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
        public DateTimeOffset? EditedAt { get; set; }
        public DateTimeOffset? DeletedAt { get; set; }
        public int? Version { get; set; }
        public byte[]? RequestHash { get; set; }
        public Guid? TargetCreatorUserId { get; set; }
        public int ReplyCount { get; set; }
        public int LikeCount { get; set; }

    }

    private sealed class MutationRow
    {
        public required string Status { get; set; }
        public Guid CommentId { get; set; }
        public Guid? ParentCommentId { get; set; }
        public string? Body { get; set; }
        public bool IsSpoiler { get; set; }
        public required string DeletionKind { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public DateTimeOffset? EditedAt { get; set; }
        public DateTimeOffset? DeletedAt { get; set; }
        public int Version { get; set; }
        public Guid TargetCreatorUserId { get; set; }
        public int ReplyCount { get; set; }
        public int LikeCount { get; set; }
    }

    private sealed class MutationStatusRow
    {
        public required string Status { get; set; }
    }
}
