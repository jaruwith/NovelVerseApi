using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Notifications;

public sealed class NotificationService(
    NovelVerseDbContext db,
    INotificationCursorCodec cursors,
    INotificationTelemetry telemetry) : INotificationService
{
    public const int DefaultPageSize = 20;
    public const int MaximumPageSize = 50;
    public const int MaximumResponseBytes = 128 * 1024;

    private static readonly JsonSerializerOptions ResponseJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    public async Task<NotificationPageResponse> GetFeedAsync(
        Guid recipientUserId,
        NotificationFeedFilter filter,
        int pageSize,
        string? cursor,
        CancellationToken cancellationToken = default)
    {
        ValidateRecipient(recipientUserId);
        ValidatePageSize(pageSize);
        var position = cursor is null ? null : cursors.Decode(cursor, recipientUserId, filter, pageSize);
        var timer = Stopwatch.StartNew();
        var rows = await db.Database.SqlQueryRaw<FeedRow>("""
            WITH viewer AS (
                SELECT EXISTS (
                    SELECT 1 FROM users
                    WHERE id = @recipient_id AND status = 'Active' AND deleted_at IS NULL
                ) AS eligible
            ), page AS (
                SELECT id, type, actor_display_snapshot, target_title_snapshot,
                       target_route_snapshot, outcome_code, created_at, read_at
                FROM notifications
                WHERE recipient_user_id = @recipient_id
                  AND (@unread_only = FALSE OR read_at IS NULL)
                  AND (@has_cursor = FALSE OR (created_at, id) < (@cursor_created_at, @cursor_id))
                  AND (SELECT eligible FROM viewer)
                ORDER BY created_at DESC, id DESC
                LIMIT @take
            )
            SELECT viewer.eligible AS "Eligible",
                   page.id AS "Id",
                   page.type AS "Type",
                   page.actor_display_snapshot AS "ActorDisplaySnapshot",
                   page.target_title_snapshot AS "TargetTitleSnapshot",
                   page.target_route_snapshot AS "TargetRouteSnapshot",
                   page.outcome_code AS "OutcomeCode",
                   page.created_at AS "CreatedAt",
                   page.read_at AS "ReadAt"
            FROM viewer
            LEFT JOIN page ON TRUE
            ORDER BY page.created_at DESC, page.id DESC
            """,
            Parameters(
                recipientUserId,
                filter == NotificationFeedFilter.Unread,
                position,
                pageSize + 1))
            .ToListAsync(cancellationToken);

        if (rows.Count == 0 || !rows[0].Eligible)
            throw new ForbiddenException("The account is not eligible to read Notifications.");

        var projected = rows.Where(row => row.Id.HasValue).Take(pageSize).Select(row =>
            new NotificationItemResponse(
                row.Id!.Value,
                NotificationWireNames.EventType(row.Type!),
                row.ActorDisplaySnapshot,
                row.TargetTitleSnapshot,
                row.TargetRouteSnapshot,
                row.OutcomeCode is null ? null : NotificationWireNames.Outcome(row.OutcomeCode),
                row.CreatedAt!.Value,
                row.ReadAt)).ToArray();
        var hasMore = rows.Count(row => row.Id.HasValue) > pageSize;
        var next = hasMore && projected.Length > 0
            ? cursors.Encode(
                recipientUserId,
                filter,
                pageSize,
                new NotificationCursorPosition(projected[^1].CreatedAt, projected[^1].Id))
            : null;
        var response = new NotificationPageResponse(projected, next);
        var responseBytes = JsonSerializer.SerializeToUtf8Bytes(response, ResponseJson).Length;
        if (responseBytes >= MaximumResponseBytes)
            throw new InvalidOperationException("Notifications feed exceeded its response-size boundary.");
        timer.Stop();
        telemetry.RecordFeed(timer.Elapsed, responseBytes);
        return response;
    }

    public async Task<NotificationUnreadCountResponse> GetUnreadCountAsync(
        Guid recipientUserId,
        CancellationToken cancellationToken = default)
    {
        ValidateRecipient(recipientUserId);
        var timer = Stopwatch.StartNew();
        var rows = await db.Database.SqlQueryRaw<CountRow>("""
            SELECT EXISTS (
                       SELECT 1 FROM users
                       WHERE id = @recipient_id AND status = 'Active' AND deleted_at IS NULL
                   ) AS "Eligible",
                   (SELECT count(*)::bigint FROM notifications
                    WHERE recipient_user_id = @recipient_id AND read_at IS NULL) AS "UnreadCount"
            """, new NpgsqlParameter<Guid>("recipient_id", recipientUserId))
            .ToListAsync(cancellationToken);
        var row = rows.Single();
        if (!row.Eligible)
            throw new ForbiddenException("The account is not eligible to read Notifications.");
        if (row.UnreadCount < 0)
            throw new InvalidOperationException("Notification unread count cannot be negative.");
        timer.Stop();
        telemetry.RecordUnread(timer.Elapsed);
        return new NotificationUnreadCountResponse(row.UnreadCount);
    }

    public async Task MarkReadAsync(
        Guid recipientUserId,
        Guid notificationId,
        CancellationToken cancellationToken = default)
    {
        ValidateRecipient(recipientUserId);
        if (notificationId == Guid.Empty)
            throw new NotFoundException("Notification was not found.");
        var rows = await db.Database.SqlQueryRaw<MarkOneRow>("""
            WITH viewer AS (
                SELECT EXISTS (
                    SELECT 1 FROM users
                    WHERE id = @recipient_id AND status = 'Active' AND deleted_at IS NULL
                ) AS eligible
            ), updated AS (
                UPDATE notifications
                SET read_at = statement_timestamp()
                WHERE id = @notification_id
                  AND recipient_user_id = @recipient_id
                  AND read_at IS NULL
                  AND (SELECT eligible FROM viewer)
                RETURNING 1
            )
            SELECT (SELECT eligible FROM viewer) AS "Eligible",
                   EXISTS (SELECT 1 FROM notifications
                           WHERE id = @notification_id AND recipient_user_id = @recipient_id) AS "Owned",
                   EXISTS (SELECT 1 FROM updated) AS "Updated"
            """,
            new NpgsqlParameter<Guid>("recipient_id", recipientUserId),
            new NpgsqlParameter<Guid>("notification_id", notificationId))
            .ToListAsync(cancellationToken);
        var row = rows.Single();
        if (!row.Eligible)
            throw new ForbiddenException("The account is not eligible to mutate Notifications.");
        if (!row.Owned)
        {
            telemetry.RecordMarkOne("not_found");
            throw new NotFoundException("Notification was not found.");
        }
        telemetry.RecordMarkOne(row.Updated ? "updated" : "already_read");
    }

    public async Task MarkAllReadAsync(
        Guid recipientUserId,
        DateTimeOffset requestCutoffUtc,
        CancellationToken cancellationToken = default)
    {
        ValidateRecipient(recipientUserId);
        if (requestCutoffUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("The server cutoff must be UTC.", nameof(requestCutoffUtc));
        var rows = await db.Database.SqlQueryRaw<MarkAllRow>("""
            WITH viewer AS (
                SELECT EXISTS (
                    SELECT 1 FROM users
                    WHERE id = @recipient_id AND status = 'Active' AND deleted_at IS NULL
                ) AS eligible
            ), updated AS (
                UPDATE notifications
                SET read_at = @request_cutoff
                WHERE recipient_user_id = @recipient_id
                  AND read_at IS NULL
                  AND created_at <= @request_cutoff
                  AND (SELECT eligible FROM viewer)
                RETURNING 1
            )
            SELECT (SELECT eligible FROM viewer) AS "Eligible",
                   (SELECT count(*)::bigint FROM updated) AS "AffectedRows"
            """,
            new NpgsqlParameter<Guid>("recipient_id", recipientUserId),
            new NpgsqlParameter<DateTimeOffset>("request_cutoff", requestCutoffUtc))
            .ToListAsync(cancellationToken);
        var row = rows.Single();
        if (!row.Eligible)
            throw new ForbiddenException("The account is not eligible to mutate Notifications.");
        telemetry.RecordMarkAll(row.AffectedRows);
    }

    private static object[] Parameters(
        Guid recipientUserId,
        bool unreadOnly,
        NotificationCursorPosition? position,
        int take) =>
    [
        new NpgsqlParameter<Guid>("recipient_id", recipientUserId),
        new NpgsqlParameter<bool>("unread_only", unreadOnly),
        new NpgsqlParameter<bool>("has_cursor", position is not null),
        new NpgsqlParameter("cursor_created_at", NpgsqlDbType.TimestampTz)
        {
            Value = position?.CreatedAt ?? (object)DBNull.Value
        },
        new NpgsqlParameter("cursor_id", NpgsqlDbType.Uuid)
        {
            Value = position?.Id ?? (object)DBNull.Value
        },
        new NpgsqlParameter<int>("take", take)
    ];

    private static void ValidateRecipient(Guid recipientUserId)
    {
        if (recipientUserId == Guid.Empty)
            throw new UnauthorizedAccessException("The access token subject is invalid.");
    }

    private static void ValidatePageSize(int pageSize)
    {
        if (pageSize is < 1 or > MaximumPageSize)
            throw new ValidationException(
                $"Page size must be between 1 and {MaximumPageSize}.",
                new Dictionary<string, string[]> { ["pageSize"] = [$"Page size must be between 1 and {MaximumPageSize}."] });
    }

    private sealed class FeedRow
    {
        public bool Eligible { get; set; }
        public Guid? Id { get; set; }
        public string? Type { get; set; }
        public string? ActorDisplaySnapshot { get; set; }
        public string? TargetTitleSnapshot { get; set; }
        public string? TargetRouteSnapshot { get; set; }
        public string? OutcomeCode { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public DateTimeOffset? ReadAt { get; set; }
    }

    private sealed class CountRow
    {
        public bool Eligible { get; set; }
        public long UnreadCount { get; set; }
    }

    private sealed class MarkOneRow
    {
        public bool Eligible { get; set; }
        public bool Owned { get; set; }
        public bool Updated { get; set; }
    }

    private sealed class MarkAllRow
    {
        public bool Eligible { get; set; }
        public long AffectedRows { get; set; }
    }
}
