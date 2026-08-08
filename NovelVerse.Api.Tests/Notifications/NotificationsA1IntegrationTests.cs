using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Application.Features.Social;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Notifications;
using NovelVerse.Infrastructure.Persistence;
using InboxNotification = NovelVerse.Domain.Entities.Notification;

namespace NovelVerse.Api.Tests.Notifications;

public sealed class NotificationsA1IntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan[] RetrySchedule =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(1),
        TimeSpan.FromHours(1)
    ];
    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    [Fact]
    public async Task MigrationSchemaHasRequiredConstraintsIndexesAndRejectsMalformedRows()
    {
        var users = await SeedUsersAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(18, applied.Length);
        Assert.EndsWith("_NotificationsA1MarkAllPerformance", applied[^1], StringComparison.Ordinal);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        var indexes = await db.Database.SqlQueryRaw<string>("""
            SELECT indexname AS "Value"
            FROM pg_indexes
            WHERE schemaname = current_schema()
              AND tablename IN ('notifications', 'notification_outbox_events')
            ORDER BY indexname
            """).ToArrayAsync();
        Assert.All(new[]
        {
            "ix_notifications_recipient_created_id",
            "ux_notifications_source_event_id",
            "ux_notifications_recipient_deduplication_key",
            "ix_notifications_actor",
            "ix_notification_outbox_pending_available",
            "ix_notification_outbox_lease_expiry",
            "ix_notification_outbox_dead_letter",
            "ix_notification_outbox_aggregate_order",
            "ix_notification_outbox_recipient",
            "ix_notification_outbox_actor",
            "ux_notification_outbox_deduplication_key"
        }, expected => Assert.Contains(expected, indexes));
        Assert.DoesNotContain("ix_notifications_unread_recipient_created_id", indexes);
        var storageOptions = await db.Database.SqlQueryRaw<string>("""
            SELECT array_to_string(reloptions, ',') AS "Value"
            FROM pg_class
            WHERE oid = 'notifications'::regclass
            """).SingleAsync();
        Assert.Contains("fillfactor=50", storageOptions, StringComparison.Ordinal);

        var constraints = await db.Database.SqlQueryRaw<string>("""
            SELECT conname AS "Value"
            FROM pg_constraint
            WHERE conrelid IN ('notifications'::regclass, 'notification_outbox_events'::regclass)
            ORDER BY conname
            """).ToArrayAsync();
        Assert.Contains("ck_notification_outbox_hash_length", constraints);
        Assert.Contains("ck_notification_outbox_payload", constraints);
        Assert.Contains("ck_notification_outbox_state", constraints);
        Assert.Contains("ck_notifications_outcome", constraints);
        Assert.Contains("ck_notifications_route", constraints);

        await AssertMalformedOutboxRejected(users.Actor.Id, users.Recipient.Id,
            eventType: "UNKNOWN", schema: 1, hashBytes: 32, payloadBytes: 1, attempt: 0);
        await AssertMalformedOutboxRejected(users.Actor.Id, users.Recipient.Id,
            eventType: "COMMENT_REPLY_CREATED", schema: 2, hashBytes: 32, payloadBytes: 1, attempt: 0);
        await AssertMalformedOutboxRejected(users.Actor.Id, users.Recipient.Id,
            eventType: "COMMENT_REPLY_CREATED", schema: 1, hashBytes: 31, payloadBytes: 1, attempt: 0);
        await AssertMalformedOutboxRejected(users.Actor.Id, users.Recipient.Id,
            eventType: "COMMENT_REPLY_CREATED", schema: 1, hashBytes: 32, payloadBytes: 5_000, attempt: 0);
        await AssertMalformedOutboxRejected(users.Actor.Id, users.Recipient.Id,
            eventType: "COMMENT_REPLY_CREATED", schema: 1, hashBytes: 32, payloadBytes: 1, attempt: 9);
    }

    [Fact]
    public async Task WriterSharesCallerTransactionAndSemanticDedupeIsSafe()
    {
        var users = await SeedUsersAsync();
        var sourceId = Guid.NewGuid();
        var intent = CommentIntent(users.Actor.Id, users.Recipient.Id, sourceId, DateTimeOffset.UtcNow);

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var profile = await db.UserProfiles.SingleAsync(item => item.UserId == users.Actor.Id);
            profile.UpdateCreatorProfile("Rolled back actor", "rolled-back-actor", DateTimeOffset.UtcNow);
            var write = await scope.ServiceProvider.GetRequiredService<INotificationOutboxWriter>()
                .AddAsync(intent);
            Assert.True(write.Inserted);
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        await using (var verify = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            Assert.False(await db.NotificationOutboxEvents.AnyAsync(item => item.SourceAggregateId == sourceId));
            Assert.NotEqual("Rolled back actor", await db.UserProfiles.Where(item => item.UserId == users.Actor.Id)
                .Select(item => item.DisplayName).SingleAsync());
        }

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var profile = await db.UserProfiles.SingleAsync(item => item.UserId == users.Actor.Id);
            profile.UpdateCreatorProfile("Committed actor", "committed-actor", DateTimeOffset.UtcNow);
            var writer = scope.ServiceProvider.GetRequiredService<INotificationOutboxWriter>();
            var first = await writer.AddAsync(intent);
            var replay = await writer.AddAsync(intent);
            Assert.True(first.Inserted);
            Assert.False(replay.Inserted);
            Assert.Equal(first.EventId, replay.EventId);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        await using (var verify = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            Assert.Equal("Committed actor", await db.UserProfiles.Where(item => item.UserId == users.Actor.Id)
                .Select(item => item.DisplayName).SingleAsync());
            Assert.Equal(1, await db.NotificationOutboxEvents.CountAsync(item => item.SourceAggregateId == sourceId));

            var distinct = CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow);
            Assert.True((await verify.ServiceProvider.GetRequiredService<INotificationOutboxWriter>()
                .AddAsync(distinct)).Inserted);
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.NotificationOutboxEvents.CountAsync(item =>
                item.RecipientUserId == users.Recipient.Id && item.EventType == NotificationEventType.CommentReplyCreated));
        }

        await using (var cancelled = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.ServiceProvider
                .GetRequiredService<INotificationOutboxWriter>()
                .AddAsync(CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow),
                    cancellation.Token));
        }
    }

    [Fact]
    public async Task WorkerMaterializesStrictVariantsAndSuppressesSelfOrIneligibleRecipients()
    {
        var users = await SeedUsersAsync();
        var now = DateTimeOffset.UtcNow;
        var intents = new[]
        {
            CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), now,
                new NotificationRouteDescriptor(NotificationRouteFamily.Story, "creator", "story", CommentId: Guid.NewGuid())),
            new NotificationEventIntent(
                NotificationEventType.ModerationReportResolved, 1, now.AddMilliseconds(1), null, null,
                users.Recipient.Id, NotificationTargetType.ModerationReport, Guid.NewGuid(),
                NotificationSourceAggregateType.ModerationReport, Guid.NewGuid(), 1,
                new ModerationNotificationPayload(NotificationOutcomeCode.Dismissed, "Reported content", null)),
            new NotificationEventIntent(
                NotificationEventType.CreatorFollowCreated, 1, now.AddMilliseconds(2), users.Actor.Id, "Actor",
                users.Recipient.Id, NotificationTargetType.CreatorProfile, Guid.NewGuid(),
                NotificationSourceAggregateType.CreatorFollow, Guid.NewGuid(), 1,
                new FollowNotificationPayload()),
            CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), now.AddMilliseconds(3), route: null),
            CommentIntent(users.Recipient.Id, users.Recipient.Id, Guid.NewGuid(), now.AddMilliseconds(4), route: null)
        };
        foreach (var intent in intents) await PersistIntentAsync(intent);
        await ProcessAvailableAsync();

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var inbox = await db.Notifications.AsNoTracking()
            .Where(item => item.RecipientUserId == users.Recipient.Id).OrderBy(item => item.CreatedAt).ToArrayAsync();
        Assert.Equal(4, inbox.Length);
        Assert.Contains(inbox, item => item.ActorUserId == users.Actor.Id && item.TargetRouteSnapshot!.StartsWith("/stories/"));
        Assert.Contains(inbox, item => item.Type == NotificationEventType.ModerationReportResolved &&
                                      item.ActorUserId == null && item.OutcomeCode == NotificationOutcomeCode.Dismissed);
        Assert.Contains(inbox, item => item.Type == NotificationEventType.CreatorFollowCreated && item.TargetRouteSnapshot == null);
        Assert.Contains(inbox, item => item.Type == NotificationEventType.CommentReplyCreated && item.TargetRouteSnapshot == null);
        Assert.Equal(1, await db.NotificationOutboxEvents.CountAsync(item =>
            item.RecipientUserId == users.Recipient.Id &&
            item.ProcessingOutcome == NotificationProcessingOutcome.Suppressed));

        await db.Users.Where(user => user.Id == users.Ineligible.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(user => user.Status, UserStatus.Suspended));
        await PersistIntentAsync(CommentIntent(users.Actor.Id, users.Ineligible.Id, Guid.NewGuid(), DateTimeOffset.UtcNow));
        await ProcessAvailableAsync();
        Assert.False(await db.Notifications.AnyAsync(item => item.RecipientUserId == users.Ineligible.Id));
        Assert.True(await db.NotificationOutboxEvents.AnyAsync(item =>
            item.RecipientUserId == users.Ineligible.Id &&
            item.ProcessingOutcome == NotificationProcessingOutcome.Suppressed));
    }

    [Fact]
    public async Task WorkerClaimsAreDisjointInvalidPayloadIsIsolatedAndCrashReplayIsIdempotent()
    {
        var users = await SeedUsersAsync();
        var eventIds = new List<Guid>();
        for (var index = 0; index < 10; index++)
            eventIds.Add(await PersistIntentAsync(CommentIntent(
                users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddTicks(index))));

        var firstOwner = Guid.NewGuid();
        var secondOwner = Guid.NewGuid();
        IReadOnlyList<ClaimedNotificationEvent> first;
        IReadOnlyList<ClaimedNotificationEvent> second;
        await using (var firstScope = fixture.RequireFactory().Services.CreateAsyncScope())
        await using (var secondScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var firstTask = firstScope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                .ClaimAsync(firstOwner, 5, Lease, 8, default);
            var secondTask = secondScope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                .ClaimAsync(secondOwner, 5, Lease, 8, default);
            await Task.WhenAll(firstTask, secondTask);
            first = await firstTask;
            second = await secondTask;
        }
        Assert.Equal(5, first.Count);
        Assert.Equal(5, second.Count);
        Assert.Empty(first.Select(item => item.EventId).Intersect(second.Select(item => item.EventId)));
        foreach (var claimed in first.Concat(second)) await ProcessClaimedAsync(claimed);

        var invalidId = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddSeconds(-2)));
        var validId = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddSeconds(-1)));
        await using (var corrupt = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            await corrupt.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Database.ExecuteSqlRawAsync(
                "UPDATE notification_outbox_events SET payload = @payload::jsonb WHERE id = @id",
                new NpgsqlParameter<string>("payload", "{\"unknown\":true}"),
                new NpgsqlParameter<Guid>("id", invalidId));
        }
        await ProcessAvailableAsync();

        await using (var verify = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var invalid = await db.NotificationOutboxEvents.AsNoTracking().SingleAsync(item => item.Id == invalidId);
            Assert.Equal(1, invalid.AttemptCount);
            Assert.NotNull(invalid.DeadLetteredAt);
            Assert.Equal("INVALID_PAYLOAD", invalid.LastErrorCode);
            Assert.True(await db.Notifications.AnyAsync(item => item.SourceEventId == validId));

            var crashEventId = await PersistIntentAsync(CommentIntent(
                users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMilliseconds(-1)));
            var crashEvent = await db.NotificationOutboxEvents.AsNoTracking().SingleAsync(item => item.Id == crashEventId);
            db.Notifications.Add(new InboxNotification(
                Guid.NewGuid(), crashEvent.RecipientUserId, crashEvent.EventType, crashEvent.ActorUserId,
                crashEvent.ActorDisplaySnapshot, crashEvent.TargetType, crashEvent.TargetId, "Target", null, null,
                crashEvent.OccurredAt, crashEvent.Id, crashEvent.DeduplicationKey));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        await ProcessAvailableAsync();
        await using (var replayVerify = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = replayVerify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var duplicateSources = await db.Notifications.GroupBy(item => item.SourceEventId)
                .Where(group => group.Count() > 1).CountAsync();
            Assert.Equal(0, duplicateSources);
        }
    }

    [Fact]
    public async Task WorkerFourLanesDrainOneHundredEventsAndStaleOwnerCannotFinalize()
    {
        var users = await SeedUsersAsync();
        var eventIds = new List<Guid>(100);
        for (var index = 0; index < 100; index++)
            eventIds.Add(await PersistIntentAsync(CommentIntent(
                users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddTicks(index))));

        var owner = Guid.NewGuid();
        IReadOnlyList<ClaimedNotificationEvent> claimed;
        await using (var claimScope = fixture.RequireFactory().Services.CreateAsyncScope())
            claimed = await claimScope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                .ClaimAsync(owner, 100, Lease, 8, default);
        Assert.Equal(100, claimed.Count);

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyLanes = 0;
        var laneCounts = new int[4];
        var lanes = Enumerable.Range(0, 4).Select(async lane =>
        {
            if (Interlocked.Increment(ref readyLanes) == 4) ready.SetResult();
            await release.Task;
            for (var index = lane; index < claimed.Count; index += 4)
            {
                await ProcessClaimedAsync(claimed[index]);
                laneCounts[lane]++;
            }
        }).ToArray();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        release.SetResult();
        await Task.WhenAll(lanes);
        Assert.Equal([25, 25, 25, 25], laneCounts);

        await using (var verify = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            Assert.Equal(100, await db.NotificationOutboxEvents.CountAsync(item =>
                eventIds.Contains(item.Id) && item.LockedBy == null && item.AttemptCount == 1 &&
                item.ProcessingOutcome == NotificationProcessingOutcome.Materialized));
            Assert.Equal(100, await db.Notifications.Where(item => eventIds.Contains(item.SourceEventId))
                .Select(item => item.SourceEventId).Distinct().CountAsync());
        }

        var staleEventId = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow));
        ClaimedNotificationEvent staleClaim;
        await using (var staleScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var store = staleScope.ServiceProvider.GetRequiredService<INotificationWorkerStore>();
            staleClaim = (await store.ClaimAsync(Guid.NewGuid(), 1, Lease, 8, default))
                .Single(item => item.EventId == staleEventId);
            var db = staleScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.NotificationOutboxEvents.Where(item => item.Id == staleEventId)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.LockedBy, Guid.NewGuid())
                    .SetProperty(item => item.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(1)));
        }
        await ProcessClaimedAsync(staleClaim);
        await using (var staleVerify = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = staleVerify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var row = await db.NotificationOutboxEvents.AsNoTracking().SingleAsync(item => item.Id == staleEventId);
            Assert.Equal(0, row.AttemptCount);
            Assert.Null(row.ProcessedAt);
            Assert.False(await db.Notifications.AnyAsync(item => item.SourceEventId == staleEventId));
        }
    }

    [Fact]
    public async Task EighthExpiredLeaseDeadLettersWithoutNinthStart()
    {
        var users = await SeedUsersAsync();
        var eventId = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-5)));
        var oldOwner = Guid.NewGuid();
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE notification_outbox_events
                SET attempt_count = 8, locked_by = @owner, locked_until = @expired
                WHERE id = @id
                """,
                new NpgsqlParameter<Guid>("owner", oldOwner),
                new NpgsqlParameter<DateTimeOffset>("expired", DateTimeOffset.UtcNow.AddMinutes(-1)),
                new NpgsqlParameter<Guid>("id", eventId));
        }
        await using (var claimScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var claimed = await claimScope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                .ClaimAsync(Guid.NewGuid(), 100, Lease, 8, default);
            Assert.DoesNotContain(claimed, item => item.EventId == eventId);
        }
        await using var verify = fixture.RequireFactory().Services.CreateAsyncScope();
        var row = await verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .NotificationOutboxEvents.AsNoTracking().SingleAsync(item => item.Id == eventId);
        Assert.Equal(8, row.AttemptCount);
        Assert.NotNull(row.DeadLetteredAt);
        Assert.Equal("LEASE_EXPIRED", row.LastErrorCode);
        Assert.Null(row.LockedBy);
    }

    [Fact]
    public async Task FeedCountReadApisAreRecipientScopedOneCommandSignedAndNoStore()
    {
        var users = await SeedUsersAsync();
        var now = DateTimeOffset.UtcNow;
        var own = new List<Guid>();
        await using (var seed = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            for (var index = 0; index < 5; index++)
            {
                var id = Guid.NewGuid();
                own.Add(id);
                db.Notifications.Add(NotificationRow(
                    id, users.Recipient.Id, users.Actor.Id, now.AddMinutes(-index), index));
            }
            db.Notifications.Add(NotificationRow(
                Guid.NewGuid(), users.Other.Id, users.Actor.Id, now.AddMinutes(1), 99));
            await db.SaveChangesAsync();
        }

        await using (var serviceScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var service = serviceScope.ServiceProvider.GetRequiredService<INotificationService>();
            var counter = serviceScope.ServiceProvider.GetRequiredService<SqlCommandCounter>();
            counter.Reset();
            var first = await service.GetFeedAsync(users.Recipient.Id, NotificationFeedFilter.All, 2, null);
            Assert.Equal(1, counter.TotalCommands);
            Assert.Equal(2, first.Items.Count);
            Assert.NotNull(first.NextCursor);
            Assert.Equal(own[0], first.Items[0].Id);
            counter.Reset();
            var second = await service.GetFeedAsync(
                users.Recipient.Id, NotificationFeedFilter.All, 2, first.NextCursor);
            Assert.Equal(1, counter.TotalCommands);
            Assert.Equal(2, second.Items.Count);
            Assert.Empty(first.Items.Select(item => item.Id).Intersect(second.Items.Select(item => item.Id)));
            await Assert.ThrowsAsync<Application.Common.Exceptions.ValidationException>(() =>
                service.GetFeedAsync(users.Other.Id, NotificationFeedFilter.All, 2, first.NextCursor));
            await Assert.ThrowsAsync<Application.Common.Exceptions.ValidationException>(() =>
                service.GetFeedAsync(users.Recipient.Id, NotificationFeedFilter.Unread, 2, first.NextCursor));

            counter.Reset();
            Assert.Equal(5, (await service.GetUnreadCountAsync(users.Recipient.Id)).UnreadCount);
            Assert.Equal(1, counter.TotalCommands);
            counter.Reset();
            await service.MarkReadAsync(users.Recipient.Id, own[0]);
            Assert.Equal(1, counter.TotalCommands);
            counter.Reset();
            await service.MarkReadAsync(users.Recipient.Id, own[0]);
            Assert.Equal(1, counter.TotalCommands);
            var otherNotificationId = serviceScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Notifications
                .Where(item => item.RecipientUserId == users.Other.Id).Select(item => item.Id).Single();
            counter.Reset();
            await Assert.ThrowsAsync<Application.Common.Exceptions.NotFoundException>(() =>
                service.MarkReadAsync(users.Recipient.Id, otherNotificationId));
            Assert.Equal(1, counter.TotalCommands);

            var cutoff = DateTimeOffset.UtcNow;
            var afterCutoff = NotificationRow(
                Guid.NewGuid(), users.Recipient.Id, users.Actor.Id, cutoff.AddMinutes(1), 500);
            serviceScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Notifications.Add(afterCutoff);
            await serviceScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().SaveChangesAsync();
            counter.Reset();
            await service.MarkAllReadAsync(users.Recipient.Id, cutoff);
            Assert.Equal(1, counter.TotalCommands);
            Assert.Equal(1, (await service.GetUnreadCountAsync(users.Recipient.Id)).UnreadCount);
            Assert.Null(await serviceScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Notifications
                .Where(item => item.Id == afterCutoff.Id).Select(item => item.ReadAt).SingleAsync());
        }

        using var client = AuthenticatedClient(users.Recipient);
        using var unauthorized = fixture.RequireFactory().CreateClient();
        using var unauthorizedResponse = await unauthorized.GetAsync("/api/v1/notifications");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedResponse.StatusCode);
        Assert.Contains("no-store", unauthorizedResponse.Headers.CacheControl!.ToString());

        using var feed = await client.GetAsync("/api/v1/notifications?pageSize=2&filter=ALL");
        Assert.Equal(HttpStatusCode.OK, feed.StatusCode);
        Assert.True(feed.Headers.CacheControl!.Private);
        Assert.True(feed.Headers.CacheControl.NoStore);
        var page = await feed.Content.ReadFromJsonAsync<NotificationPageResponse>(ApiJson);
        Assert.NotNull(page);
        Assert.All(page.Items, item => Assert.NotEqual(users.Other.Id, item.Id));

        var httpCounter = fixture.RequireFactory().Services.GetRequiredService<SqlCommandCounter>();
        httpCounter.Reset();
        for (var request = 0; request < 59; request++)
        {
            using var allowed = await client.GetAsync("/api/v1/notifications?pageSize=1&filter=ALL");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }
        using var limited = await client.GetAsync("/api/v1/notifications?pageSize=1&filter=ALL");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        Assert.Equal(59, httpCounter.TotalCommands);

        using var openApi = await fixture.RequireFactory().CreateClient().GetAsync("/openapi/v1.json");
        openApi.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await openApi.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/v1/notifications", out _));
        Assert.True(paths.TryGetProperty("/api/v1/notifications/unread-count", out _));
        Assert.True(paths.TryGetProperty("/api/v1/notifications/{notificationId}/read", out _));
        Assert.True(paths.TryGetProperty("/api/v1/notifications/read-all", out _));
    }

    [Fact]
    public async Task MarkAllReadPreservesCutoffIdempotencyConcurrentArrivalAndRecipientIsolation()
    {
        var users = await SeedUsersAsync();
        var rawCutoff = DateTimeOffset.UtcNow.AddMinutes(1).ToUniversalTime();
        var cutoff = new DateTimeOffset(rawCutoff.Ticks - rawCutoff.Ticks % 10, TimeSpan.Zero);
        var before = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id,
            cutoff.AddTicks(-10), 1_001);
        var exact = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id,
            cutoff, 1_002);
        var after = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id,
            cutoff.AddTicks(10), 1_003);
        var alreadyRead = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id,
            cutoff.AddMinutes(-1), 1_004);
        var unrelated = NotificationRow(Guid.NewGuid(), users.Other.Id, users.Actor.Id,
            cutoff.AddMinutes(-1), 1_005);

        await using (var seed = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            db.Notifications.AddRange(before, exact, after, alreadyRead, unrelated);
            await db.SaveChangesAsync();
            await db.Notifications.Where(item => item.Id == alreadyRead.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.ReadAt, cutoff.AddSeconds(-1)));
        }

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var counter = scope.ServiceProvider.GetRequiredService<SqlCommandCounter>();
            counter.Reset();
            await service.MarkAllReadAsync(users.Recipient.Id, cutoff);
            Assert.Equal(1, counter.TotalCommands);
            counter.Reset();
            await service.MarkAllReadAsync(users.Recipient.Id, cutoff);
            Assert.Equal(1, counter.TotalCommands);
        }

        await using (var verify = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var states = await verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Notifications
                .Where(item => new[] { before.Id, exact.Id, after.Id, alreadyRead.Id, unrelated.Id }.Contains(item.Id))
                .ToDictionaryAsync(item => item.Id, item => item.ReadAt);
            Assert.Equal(cutoff, states[before.Id]);
            Assert.Equal(cutoff, states[exact.Id]);
            Assert.Null(states[after.Id]);
            Assert.Equal(cutoff.AddSeconds(-1), states[alreadyRead.Id]);
            Assert.Null(states[unrelated.Id]);
        }

        string connectionString;
        await using (var connectionScope = fixture.RequireFactory().Services.CreateAsyncScope())
            connectionString = connectionScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
                .Database.GetConnectionString()!;

        var concurrentId = Guid.NewGuid();
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var insert = new NpgsqlCommand("""
                INSERT INTO notifications (
                    id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
                    target_type, target_id, target_title_snapshot, target_route_snapshot,
                    outcome_code, created_at, read_at, source_event_id, deduplication_key)
                VALUES (@id, @recipient, 'COMMENT_REPLY_CREATED', @actor, 'Actor',
                    'COMMENT', gen_random_uuid(), 'Concurrent', NULL, NULL,
                    @created_at, NULL, gen_random_uuid(), @dedupe)
                """, connection, transaction))
            {
                insert.Parameters.AddWithValue("id", concurrentId);
                insert.Parameters.AddWithValue("recipient", users.Recipient.Id);
                insert.Parameters.AddWithValue("actor", users.Actor.Id);
                insert.Parameters.AddWithValue("created_at", cutoff.AddTicks(-10));
                insert.Parameters.AddWithValue("dedupe", SHA256.HashData(concurrentId.ToByteArray()));
                await insert.ExecuteNonQueryAsync();
            }

            await using (var firstScope = fixture.RequireFactory().Services.CreateAsyncScope())
            await using (var secondScope = fixture.RequireFactory().Services.CreateAsyncScope())
            {
                var first = firstScope.ServiceProvider.GetRequiredService<INotificationService>()
                    .MarkAllReadAsync(users.Recipient.Id, cutoff);
                var second = secondScope.ServiceProvider.GetRequiredService<INotificationService>()
                    .MarkAllReadAsync(users.Recipient.Id, cutoff);
                await Task.WhenAll(first, second);
            }
            await transaction.CommitAsync();
        }

        await using var final = fixture.RequireFactory().Services.CreateAsyncScope();
        var finalDb = final.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Null(await finalDb.Notifications.Where(item => item.Id == concurrentId)
            .Select(item => item.ReadAt).SingleAsync());
        Assert.Equal(1, await finalDb.Notifications.CountAsync(item =>
            item.RecipientUserId == users.Recipient.Id && item.ReadAt == null && item.CreatedAt <= cutoff));

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var counterAfterCancellation = final.ServiceProvider.GetRequiredService<SqlCommandCounter>();
        counterAfterCancellation.Reset();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => final.ServiceProvider
            .GetRequiredService<INotificationService>()
            .MarkAllReadAsync(users.Recipient.Id, cutoff, cancelled.Token));
        Assert.Equal(1, counterAfterCancellation.TotalCommands);
        Assert.Null(await finalDb.Notifications.Where(item => item.Id == concurrentId)
            .Select(item => item.ReadAt).SingleAsync());
    }

    [Fact]
    public async Task PrivacyUnlinkDeletesRecipientStateScrubsActorStateAndIsIdempotent()
    {
        var users = await SeedUsersAsync();
        var actorEvent = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow));
        var actorOutboxEvent = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Other.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddHours(1)));
        await ProcessAvailableAsync();
        var pending = await PersistIntentAsync(CommentIntent(
            users.Other.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddHours(1)));

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var privacy = scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>();
            var actorResult = await privacy.UnlinkUserAsync(users.Actor.Id);
            Assert.True(actorResult.NotificationActorsScrubbed >= 1);
            Assert.True(actorResult.NotificationOutboxActorsScrubbed >= 1);
            var repeatedActor = await privacy.UnlinkUserAsync(users.Actor.Id);
            Assert.Equal(0, repeatedActor.NotificationActorsScrubbed);
            Assert.Equal(0, repeatedActor.NotificationOutboxActorsScrubbed);
        }

        await using (var verifyActor = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = verifyActor.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            Assert.False(await db.Notifications.AnyAsync(item => item.ActorUserId == users.Actor.Id));
            Assert.False(await db.NotificationOutboxEvents.AnyAsync(item => item.ActorUserId == users.Actor.Id));
            Assert.True(await db.Notifications.AnyAsync(item => item.SourceEventId == actorEvent && item.ActorUserId == null));
            Assert.True(await db.NotificationOutboxEvents.AnyAsync(item =>
                item.Id == actorOutboxEvent && item.ActorUserId == null && item.ActorDisplaySnapshot == null));
            var available = DateTimeOffset.UtcNow;
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE notification_outbox_events
                SET occurred_at = @available, available_at = @available
                WHERE id = @id
                """,
                new NpgsqlParameter<DateTimeOffset>("available", available),
                new NpgsqlParameter<Guid>("id", actorOutboxEvent));
        }
        await ProcessAvailableAsync();
        await using (var actorMaterialized = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = actorMaterialized.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            Assert.True(await db.Notifications.AnyAsync(item =>
                item.SourceEventId == actorOutboxEvent && item.ActorUserId == null &&
                item.ActorDisplaySnapshot == null));
        }

        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var result = await scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>()
                .UnlinkUserAsync(users.Recipient.Id);
            Assert.True(result.NotificationsDeleted >= 1);
            Assert.True(result.NotificationOutboxDeleted >= 2);
            var repeated = await scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>()
                .UnlinkUserAsync(users.Recipient.Id);
            Assert.Equal(0, repeated.NotificationsDeleted);
            Assert.Equal(0, repeated.NotificationOutboxDeleted);
        }

        await ProcessAvailableAsync();
        await using var final = fixture.RequireFactory().Services.CreateAsyncScope();
        var finalDb = final.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.False(await finalDb.Notifications.AnyAsync(item => item.RecipientUserId == users.Recipient.Id));
        Assert.False(await finalDb.NotificationOutboxEvents.AnyAsync(item => item.RecipientUserId == users.Recipient.Id));
        Assert.False(await finalDb.NotificationOutboxEvents.AnyAsync(item => item.Id == pending));
        Assert.Equal(UserStatus.Deleted, await finalDb.Users.Where(item => item.Id == users.Recipient.Id)
            .Select(item => item.Status).SingleAsync());
        Assert.True(await finalDb.Users.AnyAsync(item => item.Id == users.Other.Id && item.Status == UserStatus.Active));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecipientUnlinkAndWorkerOrderingUsesObservedAdvisoryLockQueue(bool unlinkFirst)
    {
        var users = await SeedUsersAsync();
        var eventId = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), DateTimeOffset.UtcNow.AddSeconds(-1)));
        ClaimedNotificationEvent claim;
        string connectionString;
        await using (var scope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            connectionString = db.Database.GetConnectionString()!;
            claim = (await scope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                .ClaimAsync(Guid.NewGuid(), 1, Lease, 8, default)).Single(item => item.EventId == eventId);
        }

        await using var gate = new NpgsqlConnection(connectionString);
        await gate.OpenAsync();
        await using var gateTransaction = await gate.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand(
                         "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", gate, gateTransaction))
        {
            command.Parameters.AddWithValue("key", $"notifications-user:{users.Recipient.Id:D}");
            await command.ExecuteNonQueryAsync();
        }

        Task<SocialPrivacyResult>? privacyTask = null;
        Task? workerTask = null;
        if (unlinkFirst)
        {
            privacyTask = RunPrivacyAsync(users.Recipient.Id);
            await WaitForBlockedLockSessionsAsync(connectionString, 1);
            workerTask = ProcessClaimedAsync(claim);
        }
        else
        {
            workerTask = ProcessClaimedAsync(claim);
            await WaitForBlockedLockSessionsAsync(connectionString, 1);
            privacyTask = RunPrivacyAsync(users.Recipient.Id);
        }
        await WaitForBlockedLockSessionsAsync(connectionString, 2);
        await gateTransaction.CommitAsync();
        await Task.WhenAll(privacyTask, workerTask);

        var result = await privacyTask;
        Assert.True(unlinkFirst ? result.NotificationOutboxDeleted >= 1 : result.NotificationsDeleted >= 1);
        await using var verify = fixture.RequireFactory().Services.CreateAsyncScope();
        var verifyDb = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.False(await verifyDb.Notifications.AnyAsync(item => item.RecipientUserId == users.Recipient.Id));
        Assert.False(await verifyDb.NotificationOutboxEvents.AnyAsync(item => item.RecipientUserId == users.Recipient.Id));
        Assert.Equal(UserStatus.Deleted, await verifyDb.Users.Where(item => item.Id == users.Recipient.Id)
            .Select(item => item.Status).SingleAsync());
    }

    [Fact]
    public async Task ReadConcurrencyMatrixPreservesCutoffExactCountAndRecipientIsolation()
    {
        var users = await SeedUsersAsync();
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1).ToUniversalTime();
        var same = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id, cutoff.AddMinutes(-3), 10_001);
        var first = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id, cutoff.AddMinutes(-2), 10_002);
        var second = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id, cutoff.AddMinutes(-1), 10_003);
        var after = NotificationRow(Guid.NewGuid(), users.Recipient.Id, users.Actor.Id, cutoff.AddSeconds(1), 10_004);
        var foreign = NotificationRow(Guid.NewGuid(), users.Other.Id, users.Actor.Id, cutoff.AddMinutes(-1), 10_005);
        await using (var seed = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            seed.ServiceProvider.GetRequiredService<NovelVerseDbContext>().Notifications
                .AddRange(same, first, second, after, foreign);
            await seed.ServiceProvider.GetRequiredService<NovelVerseDbContext>().SaveChangesAsync();
        }

        await using (var one = fixture.RequireFactory().Services.CreateAsyncScope())
        await using (var two = fixture.RequireFactory().Services.CreateAsyncScope())
            await Task.WhenAll(
                one.ServiceProvider.GetRequiredService<INotificationService>()
                    .MarkReadAsync(users.Recipient.Id, same.Id),
                two.ServiceProvider.GetRequiredService<INotificationService>()
                    .MarkReadAsync(users.Recipient.Id, same.Id));

        await using (var one = fixture.RequireFactory().Services.CreateAsyncScope())
        await using (var two = fixture.RequireFactory().Services.CreateAsyncScope())
            await Task.WhenAll(
                one.ServiceProvider.GetRequiredService<INotificationService>()
                    .MarkReadAsync(users.Recipient.Id, first.Id),
                two.ServiceProvider.GetRequiredService<INotificationService>()
                    .MarkReadAsync(users.Recipient.Id, second.Id));

        await using (var one = fixture.RequireFactory().Services.CreateAsyncScope())
        await using (var two = fixture.RequireFactory().Services.CreateAsyncScope())
        await using (var three = fixture.RequireFactory().Services.CreateAsyncScope())
        await using (var four = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var markAllOne = one.ServiceProvider.GetRequiredService<INotificationService>()
                .MarkAllReadAsync(users.Recipient.Id, cutoff);
            var markAllTwo = two.ServiceProvider.GetRequiredService<INotificationService>()
                .MarkAllReadAsync(users.Recipient.Id, cutoff);
            var page = three.ServiceProvider.GetRequiredService<INotificationService>()
                .GetFeedAsync(users.Recipient.Id, NotificationFeedFilter.All, 2, null);
            var count = four.ServiceProvider.GetRequiredService<INotificationService>()
                .GetUnreadCountAsync(users.Recipient.Id);
            await Task.WhenAll(markAllOne, markAllTwo, page, count);
            Assert.Equal(2, (await page).Items.Count);
        }

        await using var verify = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = verify.ServiceProvider.GetRequiredService<INotificationService>();
        var db = verify.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.NotNull(await db.Notifications.Where(item => item.Id == same.Id).Select(item => item.ReadAt).SingleAsync());
        Assert.NotNull(await db.Notifications.Where(item => item.Id == first.Id).Select(item => item.ReadAt).SingleAsync());
        Assert.NotNull(await db.Notifications.Where(item => item.Id == second.Id).Select(item => item.ReadAt).SingleAsync());
        Assert.Null(await db.Notifications.Where(item => item.Id == after.Id).Select(item => item.ReadAt).SingleAsync());
        Assert.Null(await db.Notifications.Where(item => item.Id == foreign.Id).Select(item => item.ReadAt).SingleAsync());
        Assert.Equal(1, (await service.GetUnreadCountAsync(users.Recipient.Id)).UnreadCount);
        Assert.Equal(1, (await service.GetUnreadCountAsync(users.Other.Id)).UnreadCount);

        var paginationConcurrent = NotificationRow(
            Guid.NewGuid(), users.Recipient.Id, users.Actor.Id, cutoff.AddMilliseconds(-500), 10_006);
        db.Notifications.Add(paginationConcurrent);
        await db.SaveChangesAsync();
        var snapshot = await service.GetFeedAsync(users.Recipient.Id, NotificationFeedFilter.All, 2, null);
        if (snapshot.NextCursor is not null)
        {
            await service.MarkReadAsync(users.Recipient.Id, paginationConcurrent.Id);
            var next = await service.GetFeedAsync(
                users.Recipient.Id, NotificationFeedFilter.All, 2, snapshot.NextCursor);
            Assert.Empty(snapshot.Items.Select(item => item.Id).Intersect(next.Items.Select(item => item.Id)));
        }

        var workerBefore = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), cutoff.AddSeconds(-2)));
        await ProcessAvailableAsync();
        db.ChangeTracker.Clear();
        await service.MarkAllReadAsync(users.Recipient.Id, cutoff);
        Assert.NotNull(await db.Notifications.Where(item => item.SourceEventId == workerBefore)
            .Select(item => item.ReadAt).SingleAsync());

        var workerAfterMarkAll = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), cutoff.AddSeconds(-1)));
        await service.MarkAllReadAsync(users.Recipient.Id, cutoff);
        await ProcessAvailableAsync();
        db.ChangeTracker.Clear();
        Assert.Null(await db.Notifications.Where(item => item.SourceEventId == workerAfterMarkAll)
            .Select(item => item.ReadAt).SingleAsync());

        var postCutoffWorker = await PersistIntentAsync(CommentIntent(
            users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), cutoff.AddSeconds(2)));
        await ProcessAvailableAsync();
        db.ChangeTracker.Clear();
        await service.MarkAllReadAsync(users.Recipient.Id, cutoff);
        Assert.Null(await db.Notifications.Where(item => item.SourceEventId == postCutoffWorker)
            .Select(item => item.ReadAt).SingleAsync());

        var unlinkUsers = await SeedUsersAsync();
        _ = await PersistIntentAsync(CommentIntent(
            unlinkUsers.Actor.Id, unlinkUsers.Recipient.Id, Guid.NewGuid(), cutoff.AddSeconds(-1)));
        await ProcessAvailableAsync();
        await using (var markScope = fixture.RequireFactory().Services.CreateAsyncScope())
        await using (var unlinkScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            await Task.WhenAll(
                markScope.ServiceProvider.GetRequiredService<INotificationService>()
                    .MarkAllReadAsync(unlinkUsers.Recipient.Id, cutoff),
                unlinkScope.ServiceProvider.GetRequiredService<ISocialPrivacyService>()
                    .UnlinkUserAsync(unlinkUsers.Recipient.Id));
        }

        db.ChangeTracker.Clear();
        Assert.False(await db.Notifications.AnyAsync(item => item.RecipientUserId == unlinkUsers.Recipient.Id));
        Assert.Equal(UserStatus.Deleted, await db.Users.Where(item => item.Id == unlinkUsers.Recipient.Id)
            .Select(item => item.Status).SingleAsync());
    }

    [Fact]
    public async Task PrivacyLifecycleMatrixScrubsEveryEventFamilyAndDeletesEveryRecipientState()
    {
        var users = await SeedUsersAsync();
        var now = DateTimeOffset.UtcNow.ToUniversalTime();
        var intents = new NotificationEventIntent[]
        {
            CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), now),
            new(NotificationEventType.CommentLikeCreated, 1, now.AddTicks(1), users.Actor.Id, "Actor",
                users.Recipient.Id, NotificationTargetType.Comment, Guid.NewGuid(),
                NotificationSourceAggregateType.CommentLike, Guid.NewGuid(), 1,
                new CommentNotificationPayload("Target", null)),
            new(NotificationEventType.CreatorContentCommentCreated, 1, now.AddTicks(2), users.Actor.Id, "Actor",
                users.Recipient.Id, NotificationTargetType.Comment, Guid.NewGuid(),
                NotificationSourceAggregateType.Comment, Guid.NewGuid(), 1,
                new CommentNotificationPayload("Story", null)),
            new(NotificationEventType.CreatorContentCommentCreated, 1, now.AddTicks(3), users.Actor.Id, "Actor",
                users.Recipient.Id, NotificationTargetType.Comment, Guid.NewGuid(),
                NotificationSourceAggregateType.Comment, Guid.NewGuid(), 1,
                new CommentNotificationPayload("Episode", null)),
            new(NotificationEventType.CreatorFollowCreated, 1, now.AddTicks(4), users.Actor.Id, "Actor",
                users.Recipient.Id, NotificationTargetType.CreatorProfile, Guid.NewGuid(),
                NotificationSourceAggregateType.CreatorFollow, Guid.NewGuid(), 1, new FollowNotificationPayload()),
            new(NotificationEventType.ModerationReportResolved, 1, now.AddTicks(5), null, null,
                users.Recipient.Id, NotificationTargetType.ModerationReport, Guid.NewGuid(),
                NotificationSourceAggregateType.ModerationReport, Guid.NewGuid(), 1,
                new ModerationNotificationPayload(NotificationOutcomeCode.Dismissed, "Reported content", null)),
            new(NotificationEventType.ModerationVisibilityChanged, 1, now.AddTicks(6), null, null,
                users.Recipient.Id, NotificationTargetType.Story, Guid.NewGuid(),
                NotificationSourceAggregateType.ModerationOperation, Guid.NewGuid(), 1,
                new ModerationNotificationPayload(NotificationOutcomeCode.Hidden, "Content", null)),
            new(NotificationEventType.ModerationVisibilityChanged, 1, now.AddTicks(7), null, null,
                users.Recipient.Id, NotificationTargetType.Story, Guid.NewGuid(),
                NotificationSourceAggregateType.ModerationOperation, Guid.NewGuid(), 1,
                new ModerationNotificationPayload(NotificationOutcomeCode.Restored, "Content", null))
        };
        var ids = new List<Guid>();
        foreach (var intent in intents) ids.Add(await PersistIntentAsync(intent));
        await ProcessAvailableAsync();

        var available = await PersistIntentAsync(CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), now.AddMinutes(1)));
        var retry = await PersistIntentAsync(CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), now.AddMinutes(2)));
        var dead = await PersistIntentAsync(CommentIntent(users.Actor.Id, users.Recipient.Id, Guid.NewGuid(), now.AddMinutes(3)));
        var lifecycleTime = now.AddHours(2);
        await using (var lifecycle = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = lifecycle.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            await db.NotificationOutboxEvents.Where(item => item.Id == retry).ExecuteUpdateAsync(update => update
                .SetProperty(item => item.AttemptCount, 1)
                .SetProperty(item => item.LastErrorCode, "TRANSIENT_DATABASE")
                .SetProperty(item => item.LastErrorAt, lifecycleTime)
                .SetProperty(item => item.AvailableAt, lifecycleTime.AddHours(1)));
            await db.NotificationOutboxEvents.Where(item => item.Id == dead).ExecuteUpdateAsync(update => update
                .SetProperty(item => item.AttemptCount, 8)
                .SetProperty(item => item.LastErrorCode, "INVALID_PAYLOAD")
                .SetProperty(item => item.LastErrorAt, lifecycleTime)
                .SetProperty(item => item.DeadLetteredAt, lifecycleTime));
        }

        await using (var actor = fixture.RequireFactory().Services.CreateAsyncScope())
            await actor.ServiceProvider.GetRequiredService<ISocialPrivacyService>().UnlinkUserAsync(users.Actor.Id);
        await using (var scrubbed = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = scrubbed.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            Assert.False(await db.Notifications.AnyAsync(item => item.ActorUserId == users.Actor.Id));
            Assert.False(await db.NotificationOutboxEvents.AnyAsync(item => item.ActorUserId == users.Actor.Id));
            Assert.All(await db.NotificationOutboxEvents.Where(item => new[] { available, retry, dead }.Contains(item.Id))
                .ToArrayAsync(), item => { Assert.Null(item.ActorUserId); Assert.Null(item.ActorDisplaySnapshot); });
        }

        await using (var recipient = fixture.RequireFactory().Services.CreateAsyncScope())
            await recipient.ServiceProvider.GetRequiredService<ISocialPrivacyService>().UnlinkUserAsync(users.Recipient.Id);
        await using var final = fixture.RequireFactory().Services.CreateAsyncScope();
        var finalDb = final.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.False(await finalDb.Notifications.AnyAsync(item => item.RecipientUserId == users.Recipient.Id));
        Assert.False(await finalDb.NotificationOutboxEvents.AnyAsync(item => item.RecipientUserId == users.Recipient.Id));
        Assert.True(await finalDb.Users.AnyAsync(item => item.Id == users.Other.Id && item.Status == UserStatus.Active));
    }

    private async Task<SocialPrivacyResult> RunPrivacyAsync(Guid userId)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>().UnlinkUserAsync(userId);
    }

    private static async Task WaitForBlockedLockSessionsAsync(string connectionString, int expected)
    {
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync();
        for (var attempt = 0; attempt < 200; attempt++)
        {
            await using var command = new NpgsqlCommand("""
                SELECT count(*)
                FROM pg_stat_activity
                WHERE datname = current_database()
                  AND wait_event_type = 'Lock'
                  AND query LIKE '%pg_advisory_xact_lock%'
                """, observer);
            if (Convert.ToInt32(await command.ExecuteScalarAsync()) >= expected) return;
            await Task.Delay(10);
        }
        throw new TimeoutException($"Did not observe {expected} PostgreSQL advisory-lock waiter(s).");
    }

    private async Task AssertMalformedOutboxRejected(
        Guid actorUserId,
        Guid recipientUserId,
        string eventType,
        int schema,
        int hashBytes,
        int payloadBytes,
        int attempt)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var exception = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("""
            INSERT INTO notification_outbox_events (
                id, event_type, schema_version, occurred_at, available_at,
                actor_user_id, actor_display_snapshot, recipient_user_id,
                target_type, target_id, source_aggregate_type, source_aggregate_id,
                source_aggregate_version, deduplication_key, payload, attempt_count)
            VALUES (
                gen_random_uuid(), @event_type, @schema, statement_timestamp(), statement_timestamp(),
                @actor, 'Actor', @recipient, 'COMMENT', gen_random_uuid(), 'COMMENT', gen_random_uuid(),
                1, decode(repeat('aa', @hash_bytes), 'hex'),
                jsonb_build_object('value', repeat('x', @payload_bytes)), @attempt)
            """,
            new NpgsqlParameter<string>("event_type", eventType),
            new NpgsqlParameter<int>("schema", schema),
            new NpgsqlParameter<Guid>("actor", actorUserId),
            new NpgsqlParameter<Guid>("recipient", recipientUserId),
            new NpgsqlParameter<int>("hash_bytes", hashBytes),
            new NpgsqlParameter<int>("payload_bytes", payloadBytes),
            new NpgsqlParameter<int>("attempt", attempt)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }

    private async Task<Guid> PersistIntentAsync(NotificationEventIntent intent)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var result = await scope.ServiceProvider.GetRequiredService<INotificationOutboxWriter>()
            .AddAsync(intent);
        await db.SaveChangesAsync();
        return result.EventId;
    }

    private async Task ProcessAvailableAsync()
    {
        while (true)
        {
            IReadOnlyList<ClaimedNotificationEvent> claimed;
            await using (var claimScope = fixture.RequireFactory().Services.CreateAsyncScope())
                claimed = await claimScope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                    .ClaimAsync(Guid.NewGuid(), 100, Lease, 8, default);
            if (claimed.Count == 0) return;
            foreach (var item in claimed) await ProcessClaimedAsync(item);
        }
    }

    private async Task ProcessClaimedAsync(ClaimedNotificationEvent claimed)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
            .ProcessClaimedAsync(claimed, Lease, RetrySchedule, 8, default);
    }

    private HttpClient AuthenticatedClient(User user)
    {
        using var scope = fixture.RequireFactory().Services.CreateScope();
        var accessToken = scope.ServiceProvider.GetRequiredService<ITokenService>()
            .CreateTokenPair(user).AccessToken;
        var client = fixture.RequireFactory().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<SeedUsers> SeedUsersAsync()
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var actor = new User(Guid.NewGuid(), now); actor.Activate(now);
        var recipient = new User(Guid.NewGuid(), now); recipient.Activate(now);
        var other = new User(Guid.NewGuid(), now); other.Activate(now);
        var ineligible = new User(Guid.NewGuid(), now); ineligible.Activate(now);
        db.AddRange(actor, recipient, other, ineligible,
            new UserProfile(Guid.NewGuid(), actor.Id, "Actor", now),
            new UserProfile(Guid.NewGuid(), recipient.Id, "Recipient", now),
            new UserProfile(Guid.NewGuid(), other.Id, "Other", now),
            new UserProfile(Guid.NewGuid(), ineligible.Id, "Ineligible", now));
        await db.SaveChangesAsync();
        return new SeedUsers(actor, recipient, other, ineligible);
    }

    private static NotificationEventIntent CommentIntent(
        Guid actor,
        Guid recipient,
        Guid sourceId,
        DateTimeOffset occurredAt,
        NotificationRouteDescriptor? route = null) =>
        new(
            NotificationEventType.CommentReplyCreated,
            1,
            occurredAt.ToUniversalTime(),
            actor,
            "Actor",
            recipient,
            NotificationTargetType.Comment,
            sourceId,
            NotificationSourceAggregateType.Comment,
            sourceId,
            1,
            new CommentNotificationPayload("Target", route));

    private static InboxNotification NotificationRow(
        Guid id,
        Guid recipient,
        Guid actor,
        DateTimeOffset createdAt,
        int key) =>
        new(
            id,
            recipient,
            NotificationEventType.CommentReplyCreated,
            actor,
            "Actor",
            NotificationTargetType.Comment,
            Guid.NewGuid(),
            $"Target {key}",
            null,
            null,
            createdAt.ToUniversalTime(),
            Guid.NewGuid(),
            SHA256.HashData(BitConverter.GetBytes(key)));

    private sealed record SeedUsers(User Actor, User Recipient, User Other, User Ineligible);
}
