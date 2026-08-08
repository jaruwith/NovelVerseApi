using Microsoft.Extensions.Options;
using NovelVerse.Application.Features.Notifications;

namespace NovelVerse.Api.RateLimiting;

public enum NotificationRateLimitPolicy
{
    Feed,
    UnreadCount,
    MarkOne,
    MarkAll
}

public sealed class NotificationRateLimitOptions
{
    public int FeedPermitLimit { get; set; } = 60;
    public int UnreadPermitLimit { get; set; } = 120;
    public int MarkOnePermitLimit { get; set; } = 60;
    public int MarkAllPermitLimit { get; set; } = 10;
    public int WindowSeconds { get; set; } = 60;
    public int MaxPartitions { get; set; } = 4_096;
    public int IdleEvictionSeconds { get; set; } = 120;
}

public sealed class NotificationsRateLimiter(
    IOptions<NotificationRateLimitOptions> configured,
    TimeProvider clock,
    INotificationTelemetry telemetry)
{
    private readonly object _gate = new();
    private readonly Dictionary<(NotificationRateLimitPolicy Policy, Guid Actor), Bucket> _buckets = [];

    public int PartitionCount
    {
        get { lock (_gate) return _buckets.Count; }
    }

    public bool TryAcquire(
        NotificationRateLimitPolicy policy,
        Guid actorUserId,
        out int retryAfterSeconds)
    {
        var options = configured.Value;
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            EvictIdle(now, options);
            var key = (policy, actorUserId);
            if (!_buckets.TryGetValue(key, out var bucket))
            {
                if (_buckets.Count >= options.MaxPartitions)
                {
                    retryAfterSeconds = Math.Max(1, options.WindowSeconds);
                    telemetry.RecordRateLimit(policy.ToString(), "capacity_rejected");
                    return false;
                }
                bucket = new Bucket(now, now, 0);
                _buckets.Add(key, bucket);
            }

            var window = TimeSpan.FromSeconds(options.WindowSeconds);
            if (now - bucket.WindowStartedAt >= window)
                bucket = bucket with { WindowStartedAt = now, Count = 0 };
            bucket = bucket with { LastSeenAt = now };
            var limit = Limit(policy, options);
            if (bucket.Count >= limit)
            {
                _buckets[key] = bucket;
                retryAfterSeconds = Math.Max(1,
                    (int)Math.Ceiling((bucket.WindowStartedAt + window - now).TotalSeconds));
                telemetry.RecordRateLimit(policy.ToString(), "rejected");
                return false;
            }
            _buckets[key] = bucket with { Count = bucket.Count + 1 };
            retryAfterSeconds = 0;
            telemetry.RecordRateLimit(policy.ToString(), "accepted");
            return true;
        }
    }

    private void EvictIdle(DateTimeOffset now, NotificationRateLimitOptions options)
    {
        var idle = TimeSpan.FromSeconds(options.IdleEvictionSeconds);
        foreach (var key in _buckets.Where(pair => now - pair.Value.LastSeenAt >= idle)
                     .Select(pair => pair.Key).ToArray())
            _buckets.Remove(key);
    }

    private static int Limit(NotificationRateLimitPolicy policy, NotificationRateLimitOptions options) =>
        policy switch
        {
            NotificationRateLimitPolicy.Feed => options.FeedPermitLimit,
            NotificationRateLimitPolicy.UnreadCount => options.UnreadPermitLimit,
            NotificationRateLimitPolicy.MarkOne => options.MarkOnePermitLimit,
            NotificationRateLimitPolicy.MarkAll => options.MarkAllPermitLimit,
            _ => throw new ArgumentOutOfRangeException(nameof(policy))
        };

    private sealed record Bucket(DateTimeOffset WindowStartedAt, DateTimeOffset LastSeenAt, int Count);
}
