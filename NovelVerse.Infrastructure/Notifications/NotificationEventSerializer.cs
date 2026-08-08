using System.Text.Json;
using System.Text.Json.Serialization;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Application.Features.Story.Services;
using NovelVerse.Domain.Enums;
using NovelVerse.Domain.Rules;

namespace NovelVerse.Infrastructure.Notifications;

internal sealed record MaterializedNotificationData(
    string? TargetTitle,
    string? TargetRoute,
    NotificationOutcomeCode? Outcome);

internal static class NotificationEventSerializer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    public static string Serialize(NotificationEventIntent intent)
    {
        ValidateEnvelope(intent);
        return intent.EventType switch
        {
            NotificationEventType.CommentReplyCreated or
            NotificationEventType.CommentLikeCreated or
            NotificationEventType.CreatorContentCommentCreated =>
                JsonSerializer.Serialize(RequirePayload<CommentNotificationPayload>(intent), Json),
            NotificationEventType.CreatorFollowCreated =>
                JsonSerializer.Serialize(RequirePayload<FollowNotificationPayload>(intent), Json),
            NotificationEventType.ModerationReportResolved or
            NotificationEventType.ModerationVisibilityChanged =>
                JsonSerializer.Serialize(RequirePayload<ModerationNotificationPayload>(intent), Json),
            _ => throw Invalid("Unsupported Notification event type.")
        };
    }

    public static MaterializedNotificationData Deserialize(
        NotificationEventType eventType,
        int schemaVersion,
        string payload)
    {
        if (schemaVersion != 1)
            throw new NotificationContractException("UNSUPPORTED_SCHEMA");
        try
        {
            return eventType switch
            {
                NotificationEventType.CommentReplyCreated or
                NotificationEventType.CommentLikeCreated or
                NotificationEventType.CreatorContentCommentCreated =>
                    FromComment(Deserialize<CommentNotificationPayload>(payload)),
                NotificationEventType.CreatorFollowCreated =>
                    FromFollow(Deserialize<FollowNotificationPayload>(payload)),
                NotificationEventType.ModerationReportResolved =>
                    FromModeration(Deserialize<ModerationNotificationPayload>(payload), report: true),
                NotificationEventType.ModerationVisibilityChanged =>
                    FromModeration(Deserialize<ModerationNotificationPayload>(payload), report: false),
                _ => throw new NotificationContractException("INVALID_EVENT_TYPE")
            };
        }
        catch (NotificationContractException)
        {
            throw;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new NotificationContractException("INVALID_PAYLOAD");
        }
    }

    public static NotificationOutcomeCode? Outcome(NotificationEventIntent intent) =>
        intent.Payload is ModerationNotificationPayload moderation ? moderation.Outcome : null;

    private static void ValidateEnvelope(NotificationEventIntent intent)
    {
        if (intent.SchemaVersion != 1)
            throw Invalid("Only Notification schema version 1 is supported.");
        if (intent.RecipientUserId == Guid.Empty || intent.TargetId == Guid.Empty ||
            intent.SourceAggregateId == Guid.Empty || intent.SourceAggregateVersion < 1)
            throw Invalid("Notification event identities and versions are invalid.");
        NotificationSafetyRules.RequireUtc(intent.OccurredAt, nameof(intent.OccurredAt));
        _ = NotificationSafetyRules.NormalizeOptionalPlainText(
            intent.ActorDisplaySnapshot, 100, nameof(intent.ActorDisplaySnapshot));

        switch (intent.EventType)
        {
            case NotificationEventType.CommentReplyCreated:
            case NotificationEventType.CommentLikeCreated:
            case NotificationEventType.CreatorContentCommentCreated:
                if (intent.ActorUserId is null || intent.TargetType != NotificationTargetType.Comment)
                    throw Invalid("Interpersonal Comment events require an actor and Comment target.");
                _ = FromComment(RequirePayload<CommentNotificationPayload>(intent));
                break;
            case NotificationEventType.CreatorFollowCreated:
                if (intent.ActorUserId is null || intent.TargetType != NotificationTargetType.CreatorProfile)
                    throw Invalid("Follow events require an actor and CreatorProfile target.");
                _ = RequirePayload<FollowNotificationPayload>(intent);
                break;
            case NotificationEventType.ModerationReportResolved:
                if (intent.ActorUserId is not null || intent.TargetType != NotificationTargetType.ModerationReport)
                    throw Invalid("Report outcomes are system events with ModerationReport targets.");
                _ = FromModeration(RequirePayload<ModerationNotificationPayload>(intent), report: true);
                break;
            case NotificationEventType.ModerationVisibilityChanged:
                if (intent.ActorUserId is not null || intent.TargetType == NotificationTargetType.ModerationReport)
                    throw Invalid("Visibility outcomes are system events with content/profile targets.");
                _ = FromModeration(RequirePayload<ModerationNotificationPayload>(intent), report: false);
                break;
            default:
                throw Invalid("Unsupported Notification event type.");
        }
    }

    private static MaterializedNotificationData FromComment(CommentNotificationPayload payload) =>
        new(
            NotificationSafetyRules.NormalizeOptionalPlainText(payload.TargetTitle, 200, nameof(payload.TargetTitle)),
            BuildRoute(payload.Route),
            null);

    private static MaterializedNotificationData FromFollow(FollowNotificationPayload payload) =>
        new(null, null, null);

    private static MaterializedNotificationData FromModeration(
        ModerationNotificationPayload payload,
        bool report)
    {
        var valid = report
            ? payload.Outcome is NotificationOutcomeCode.Dismissed or NotificationOutcomeCode.ActionTaken
            : payload.Outcome is NotificationOutcomeCode.Hidden or NotificationOutcomeCode.Restored;
        if (!valid) throw new NotificationContractException("INVALID_PAYLOAD");
        return new(
            NotificationSafetyRules.NormalizeOptionalPlainText(payload.TargetTitle, 200, nameof(payload.TargetTitle)),
            BuildRoute(payload.Route),
            payload.Outcome);
    }

    private static string? BuildRoute(NotificationRouteDescriptor? route)
    {
        if (route is null) return null;
        if (!SlugGenerator.IsValid(route.CreatorSlug) || !SlugGenerator.IsValid(route.StorySlug))
            throw new NotificationContractException("INVALID_PAYLOAD");
        if (route.CommentId == Guid.Empty)
            throw new NotificationContractException("INVALID_PAYLOAD");

        var creator = Uri.EscapeDataString(route.CreatorSlug);
        var story = Uri.EscapeDataString(route.StorySlug);
        string path;
        if (route.Family == NotificationRouteFamily.Story)
        {
            if (route.EpisodeSlug is not null)
                throw new NotificationContractException("INVALID_PAYLOAD");
            path = $"/stories/{creator}/{story}";
        }
        else
        {
            if (route.EpisodeSlug is null || !SlugGenerator.IsValid(route.EpisodeSlug))
                throw new NotificationContractException("INVALID_PAYLOAD");
            var prefix = route.Family switch
            {
                NotificationRouteFamily.Novel => "read-novel",
                NotificationRouteFamily.Comic => "read-comic",
                NotificationRouteFamily.Video => "watch-video",
                _ => throw new NotificationContractException("INVALID_PAYLOAD")
            };
            path = $"/{prefix}/{creator}/{story}/{Uri.EscapeDataString(route.EpisodeSlug)}";
        }

        if (route.CommentId is { } commentId)
            path += $"#comment-{commentId:D}";
        if (path.Length > 512)
            throw new NotificationContractException("INVALID_PAYLOAD");
        return path;
    }

    private static T RequirePayload<T>(NotificationEventIntent intent) where T : INotificationEventPayload =>
        intent.Payload is T payload
            ? payload
            : throw Invalid("Notification payload does not match its event type.");

    private static T Deserialize<T>(string payload) where T : INotificationEventPayload =>
        JsonSerializer.Deserialize<T>(payload, Json)
        ?? throw new NotificationContractException("INVALID_PAYLOAD");

    private static ValidationException Invalid(string message) =>
        new(message, new Dictionary<string, string[]> { ["notification"] = [message] });
}

internal sealed class NotificationContractException(string errorCode) : Exception
{
    public string ErrorCode { get; } = errorCode;
}
