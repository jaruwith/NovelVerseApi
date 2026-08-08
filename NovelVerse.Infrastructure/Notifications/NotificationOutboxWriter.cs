using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Notifications;

public sealed class NotificationOutboxWriter(NovelVerseDbContext db) : INotificationOutboxWriter
{
    public async Task<NotificationOutboxWriteResult> AddAsync(
        NotificationEventIntent intent,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var payload = NotificationEventSerializer.Serialize(intent);
        var deduplicationKey = ComputeDeduplicationKey(intent);

        var local = db.NotificationOutboxEvents.Local
            .FirstOrDefault(item => item.DeduplicationKey.AsSpan().SequenceEqual(deduplicationKey));
        var existing = local ?? await db.NotificationOutboxEvents.AsNoTracking()
            .SingleOrDefaultAsync(item => item.DeduplicationKey == deduplicationKey, cancellationToken);
        if (existing is not null)
        {
            if (!Equivalent(existing, intent, payload))
                throw new ConflictException("Notification semantic identity conflict.");
            return new NotificationOutboxWriteResult(existing.Id, Inserted: false);
        }

        var eventId = Guid.NewGuid();
        db.NotificationOutboxEvents.Add(new NotificationOutboxEvent(
            eventId,
            intent.EventType,
            intent.SchemaVersion,
            intent.OccurredAt,
            intent.OccurredAt,
            intent.ActorUserId,
            intent.ActorDisplaySnapshot,
            intent.RecipientUserId,
            intent.TargetType,
            intent.TargetId,
            intent.SourceAggregateType,
            intent.SourceAggregateId,
            intent.SourceAggregateVersion,
            deduplicationKey,
            payload));
        return new NotificationOutboxWriteResult(eventId, Inserted: true);
    }

    internal static byte[] ComputeDeduplicationKey(NotificationEventIntent intent)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, NotificationWireNames.EventType(intent.EventType));
        switch (intent.EventType)
        {
            case NotificationEventType.CommentReplyCreated:
            case NotificationEventType.CreatorContentCommentCreated:
                Append(hash, intent.SourceAggregateId);
                Append(hash, intent.RecipientUserId);
                break;
            case NotificationEventType.CommentLikeCreated:
                Append(hash, intent.TargetId);
                Append(hash, intent.ActorUserId ?? Guid.Empty);
                Append(hash, intent.RecipientUserId);
                break;
            case NotificationEventType.CreatorFollowCreated:
                Append(hash, intent.ActorUserId ?? Guid.Empty);
                Append(hash, intent.TargetId);
                Append(hash, intent.RecipientUserId);
                break;
            case NotificationEventType.ModerationReportResolved:
                Append(hash, intent.SourceAggregateId);
                Append(hash, NotificationWireNames.Outcome(
                    NotificationEventSerializer.Outcome(intent)
                    ?? throw new InvalidOperationException("Outcome is required.")));
                Append(hash, intent.RecipientUserId);
                break;
            case NotificationEventType.ModerationVisibilityChanged:
                Append(hash, intent.SourceAggregateId);
                Append(hash, NotificationWireNames.TargetType(intent.TargetType));
                Append(hash, intent.TargetId);
                Append(hash, intent.RecipientUserId);
                break;
            default:
                throw new InvalidOperationException("Unsupported Notification event type.");
        }
        return hash.GetHashAndReset();
    }

    private static bool Equivalent(
        NotificationOutboxEvent existing,
        NotificationEventIntent intent,
        string payload)
    {
        if (existing.EventType != intent.EventType ||
            existing.ActorUserId != intent.ActorUserId ||
            existing.RecipientUserId != intent.RecipientUserId ||
            existing.TargetType != intent.TargetType ||
            existing.TargetId != intent.TargetId ||
            existing.SourceAggregateType != intent.SourceAggregateType)
            return false;

        if (intent.EventType is NotificationEventType.CommentLikeCreated or
            NotificationEventType.CreatorFollowCreated)
        {
            // Like/Follow are lifetime semantic relationships. A later activation may
            // have a new relationship row and newer safe snapshots, but it is still
            // the same actor/target/recipient fact and must remain ALREADY_NOTIFIED.
            return true;
        }

        return existing.SourceAggregateId == intent.SourceAggregateId &&
               existing.SourceAggregateVersion == intent.SourceAggregateVersion &&
               string.Equals(existing.Payload, payload, StringComparison.Ordinal);
    }

    private static void Append(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value.Normalize(NormalizationForm.FormC));
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }

    private static void Append(IncrementalHash hash, Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }
}
