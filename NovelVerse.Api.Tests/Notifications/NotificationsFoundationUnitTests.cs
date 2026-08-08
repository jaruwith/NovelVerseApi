using Microsoft.Extensions.Options;
using NovelVerse.Api.RateLimiting;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Notifications;

namespace NovelVerse.Api.Tests.Notifications;

public sealed class NotificationsFoundationUnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 4, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DomainEnvelopeEnforcesUtcHashPayloadAndPlainTextBounds()
    {
        var valid = Outbox(new byte[32], "{}", Now, "Safe actor");
        Assert.Equal(32, valid.DeduplicationKey.Length);
        Assert.Throws<ArgumentException>(() => Outbox(new byte[31], "{}", Now, null));
        Assert.Throws<ArgumentException>(() => Outbox(new byte[32], "{}", Now.ToOffset(TimeSpan.FromHours(7)), null));
        Assert.Throws<ArgumentException>(() => Outbox(new byte[32],
            "{\"value\":\"" + new string('x', NotificationOutboxEvent.MaximumPayloadBytes) + "\"}", Now, null));
        Assert.Throws<ArgumentException>(() => Outbox(new byte[32], "{}", Now, "unsafe\u202Eactor"));
        Assert.Throws<ArgumentException>(() => Outbox(new byte[32], "{}", Now, new string('a', 101)));
    }

    [Fact]
    public void RetryPolicyMatchesApprovedEightStartSchedule()
    {
        TimeSpan[] schedule =
        [
            TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2),
            TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(1),
            TimeSpan.FromHours(1)
        ];
        Assert.Equal(schedule, Enumerable.Range(1, 7)
            .Select(attempt => NotificationRetryPolicy.DelayAfterFailedAttempt(attempt, schedule, 8)));
        Assert.False(NotificationRetryPolicy.MustDeadLetter(7, permanent: false, 8));
        Assert.True(NotificationRetryPolicy.MustDeadLetter(8, permanent: false, 8));
        Assert.True(NotificationRetryPolicy.MustDeadLetter(1, permanent: true, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NotificationRetryPolicy.DelayAfterFailedAttempt(8, schedule, 8));
    }

    [Fact]
    public void CursorIsCanonicalAuthenticatedAndRequestBoundWithRotation()
    {
        var firstKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray());
        var secondKey = Convert.ToBase64String(Enumerable.Range(33, 32).Select(value => (byte)value).ToArray());
        using var telemetry = new NotificationTelemetry();
        var first = new NotificationCursorCodec(Options.Create(new NotificationCursorOptions
        {
            CurrentKeyId = "k1",
            CurrentKeyBase64 = firstKey
        }), telemetry);
        var recipient = Guid.NewGuid();
        var position = new NotificationCursorPosition(Now, Guid.NewGuid());
        var token = first.Encode(recipient, NotificationFeedFilter.All, 20, position);
        Assert.DoesNotContain('=', token);
        Assert.Equal(position, first.Decode(token, recipient, NotificationFeedFilter.All, 20));
        Assert.Throws<ValidationException>(() => first.Decode(token, Guid.NewGuid(), NotificationFeedFilter.All, 20));
        Assert.Throws<ValidationException>(() => first.Decode(token, recipient, NotificationFeedFilter.Unread, 20));
        Assert.Throws<ValidationException>(() => first.Decode(token, recipient, NotificationFeedFilter.All, 50));
        var replacement = token[..^1] + (token[^1] == 'A' ? 'B' : 'A');
        Assert.Throws<ValidationException>(() => first.Decode(replacement, recipient, NotificationFeedFilter.All, 20));

        var rotated = new NotificationCursorCodec(Options.Create(new NotificationCursorOptions
        {
            CurrentKeyId = "k2",
            CurrentKeyBase64 = secondKey,
            PreviousKeys = new Dictionary<string, string> { ["k1"] = firstKey }
        }), telemetry);
        Assert.Equal(position, rotated.Decode(token, recipient, NotificationFeedFilter.All, 20));
        Assert.NotEqual(token, rotated.Encode(recipient, NotificationFeedFilter.All, 20, position));
    }

    [Fact]
    public void RecipientRateLimitsAreIndependentZeroQueueAndMemoryBounded()
    {
        var clock = new ManualTimeProvider(Now);
        using var telemetry = new NotificationTelemetry();
        var limiter = new NotificationsRateLimiter(Options.Create(new NotificationRateLimitOptions
        {
            FeedPermitLimit = 2,
            UnreadPermitLimit = 2,
            MarkOnePermitLimit = 2,
            MarkAllPermitLimit = 2,
            WindowSeconds = 60,
            MaxPartitions = 16,
            IdleEvictionSeconds = 120
        }), clock, telemetry);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Assert.True(limiter.TryAcquire(NotificationRateLimitPolicy.Feed, first, out _));
        Assert.True(limiter.TryAcquire(NotificationRateLimitPolicy.Feed, first, out _));
        Assert.False(limiter.TryAcquire(NotificationRateLimitPolicy.Feed, first, out var retry));
        Assert.InRange(retry, 1, 60);
        Assert.True(limiter.TryAcquire(NotificationRateLimitPolicy.Feed, second, out _));

        for (var index = 0; index < 100; index++)
            limiter.TryAcquire(NotificationRateLimitPolicy.MarkOne, Guid.NewGuid(), out _);
        Assert.Equal(16, limiter.PartitionCount);
        clock.Advance(TimeSpan.FromSeconds(121));
        Assert.True(limiter.TryAcquire(NotificationRateLimitPolicy.MarkAll, Guid.NewGuid(), out _));
        Assert.Equal(1, limiter.PartitionCount);
    }

    private static NotificationOutboxEvent Outbox(
        byte[] hash,
        string payload,
        DateTimeOffset occurredAt,
        string? actor) =>
        new(
            Guid.NewGuid(),
            NotificationEventType.CommentReplyCreated,
            1,
            occurredAt,
            occurredAt,
            Guid.NewGuid(),
            actor,
            Guid.NewGuid(),
            NotificationTargetType.Comment,
            Guid.NewGuid(),
            NotificationSourceAggregateType.Comment,
            Guid.NewGuid(),
            1,
            hash,
            payload);

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan value) => _now = _now.Add(value);
    }
}
