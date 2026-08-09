using System.Data;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Infrastructure.Notifications;

public sealed class NotificationWorkerOptions
{
    public const string SectionName = "Notifications:Worker";
    public bool Enabled { get; set; } = true;
    public int PollIntervalMilliseconds { get; set; } = 2_000;
    public int BatchSize { get; set; } = 100;
    public int Concurrency { get; set; } = 4;
    public int LeaseSeconds { get; set; } = 30;
    public int RenewalSeconds { get; set; } = 10;
    public int MaximumAttempts { get; set; } = 8;
    public int PerformanceDiagnosticsEventCount { get; set; }
    // Keep the bind target empty: ConfigurationBinder appends array values to an
    // initialized array, which would silently duplicate the approved schedule.
    public int[] RetryDelaySeconds { get; set; } = [];
}

internal sealed class NotificationWorkerOptionsValidator : IValidateOptions<NotificationWorkerOptions>
{
    public ValidateOptionsResult Validate(string? name, NotificationWorkerOptions options)
    {
        if (options.PollIntervalMilliseconds is < 100 or > 60_000 ||
            options.BatchSize is < 1 or > 100 ||
            options.Concurrency is < 1 or > 16 ||
            options.LeaseSeconds is < 10 or > 300 ||
            options.RenewalSeconds < 1 || options.RenewalSeconds * 2 >= options.LeaseSeconds ||
            options.MaximumAttempts != NotificationOutboxEvent.MaximumAttempts ||
            options.PerformanceDiagnosticsEventCount is < 0 or > 20_000 ||
            options.RetryDelaySeconds.Length != options.MaximumAttempts - 1 ||
            options.RetryDelaySeconds.Any(delay => delay is < 1 or > 86_400))
            return ValidateOptionsResult.Fail("Notifications worker options violate the approved bounded reliability model.");
        return ValidateOptionsResult.Success;
    }
}

public static class NotificationRetryPolicy
{
    public static TimeSpan DelayAfterFailedAttempt(
        int attempt,
        IReadOnlyList<TimeSpan> retrySchedule,
        int maximumAttempts)
    {
        if (attempt < 1 || attempt >= maximumAttempts)
            throw new ArgumentOutOfRangeException(nameof(attempt));
        if (retrySchedule.Count != maximumAttempts - 1)
            throw new ArgumentException("Retry schedule does not match the maximum attempt count.", nameof(retrySchedule));
        return retrySchedule[attempt - 1];
    }

    public static bool MustDeadLetter(int attempt, bool permanent, int maximumAttempts) =>
        permanent || attempt >= maximumAttempts;
}

internal sealed class NotificationWorkerStore(
    NovelVerseDbContext db,
    TimeProvider clock,
    INotificationTelemetry telemetry,
    NotificationWorkerPerformanceDiagnostics performance,
    INotificationProcessEvidence evidence) : INotificationWorkerStore
{
    public async Task<IReadOnlyList<ClaimedNotificationEvent>> ClaimAsync(
        Guid ownerId,
        int batchSize,
        TimeSpan leaseDuration,
        int maximumAttempts,
        CancellationToken cancellationToken)
    {
        var now = UtcNow();
        await using var evidenceTransaction = evidence.Enabled
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var rows = await db.Database.SqlQueryRaw<ClaimRow>("""
            WITH expired_terminal AS (
                UPDATE notification_outbox_events
                SET dead_lettered_at = @now,
                    last_error_code = 'LEASE_EXPIRED',
                    last_error_at = @now,
                    locked_by = NULL,
                    locked_until = NULL
                WHERE processed_at IS NULL
                  AND dead_lettered_at IS NULL
                  AND locked_until <= @now
                  AND attempt_count >= @maximum_attempts
                RETURNING id
            ), candidates AS (
                SELECT candidate.id
                FROM notification_outbox_events candidate
                WHERE candidate.processed_at IS NULL
                  AND candidate.dead_lettered_at IS NULL
                  AND candidate.available_at <= @now
                  AND (candidate.locked_until IS NULL OR candidate.locked_until <= @now)
                  AND candidate.attempt_count < @maximum_attempts
                  AND NOT EXISTS (
                      SELECT 1
                      FROM notification_outbox_events earlier
                      WHERE earlier.source_aggregate_type = candidate.source_aggregate_type
                        AND earlier.source_aggregate_id = candidate.source_aggregate_id
                        AND earlier.source_aggregate_version < candidate.source_aggregate_version
                        AND earlier.processed_at IS NULL
                        AND earlier.dead_lettered_at IS NULL
                  )
                ORDER BY candidate.available_at, candidate.occurred_at, candidate.id
                FOR UPDATE SKIP LOCKED
                LIMIT @batch_size
            ), claimed AS (
                UPDATE notification_outbox_events item
                SET locked_by = @owner_id,
                    locked_until = @locked_until
                FROM candidates
                WHERE item.id = candidates.id
                RETURNING item.id, item.actor_user_id, item.recipient_user_id
            )
            SELECT id AS "EventId", @owner_id::uuid AS "OwnerId",
                   actor_user_id AS "ActorUserId", recipient_user_id AS "RecipientUserId"
            FROM claimed
            """,
            new NpgsqlParameter<DateTimeOffset>("now", now),
            new NpgsqlParameter<int>("maximum_attempts", maximumAttempts),
            new NpgsqlParameter<int>("batch_size", batchSize),
            new NpgsqlParameter<Guid>("owner_id", ownerId),
            new NpgsqlParameter<DateTimeOffset>("locked_until", now.Add(leaseDuration)))
            .ToListAsync(cancellationToken);
        if (evidence.Enabled)
        {
            foreach (var row in rows)
                await evidence.ReachAsync("before_claim_commit", row.EventId, ownerId, cancellationToken);
            await evidenceTransaction!.CommitAsync(cancellationToken);
            foreach (var row in rows)
                await evidence.ReachAsync("after_claim_commit", row.EventId, ownerId, cancellationToken);
        }
        var backlog = await db.Database.SqlQueryRaw<NotificationBacklogRow>("""
            SELECT COUNT(*) FILTER (
                       WHERE processed_at IS NULL AND dead_lettered_at IS NULL
                   )::bigint AS "Pending",
                   COALESCE(EXTRACT(EPOCH FROM (
                       @now - MIN(occurred_at) FILTER (
                           WHERE processed_at IS NULL AND dead_lettered_at IS NULL
                       )
                   )), 0)::double precision AS "OldestAgeSeconds",
                   COUNT(*) FILTER (WHERE dead_lettered_at IS NOT NULL)::bigint AS "DeadLetters"
            FROM notification_outbox_events
            """, new NpgsqlParameter<DateTimeOffset>("now", now))
            .SingleAsync(cancellationToken);
        telemetry.SetBacklog(backlog.Pending, backlog.OldestAgeSeconds, backlog.DeadLetters);
        return rows.Select(row => new ClaimedNotificationEvent(
            row.EventId, row.OwnerId, row.ActorUserId, row.RecipientUserId)).ToArray();
    }

    private sealed record NotificationBacklogRow(long Pending, double OldestAgeSeconds, long DeadLetters);

    public Task<int> RenewLeasesAsync(
        Guid ownerId,
        IReadOnlyCollection<Guid> eventIds,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken)
    {
        if (eventIds.Count == 0) return Task.FromResult(0);
        var now = UtcNow();
        return db.NotificationOutboxEvents
            .Where(item => eventIds.Contains(item.Id) &&
                           item.LockedBy == ownerId &&
                           item.ProcessedAt == null &&
                           item.DeadLetteredAt == null &&
                           item.LockedUntil > now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.LockedUntil, now.Add(leaseDuration)), cancellationToken);
    }

    public async Task ProcessClaimedAsync(
        ClaimedNotificationEvent claimed,
        TimeSpan leaseDuration,
        IReadOnlyList<TimeSpan> retrySchedule,
        int maximumAttempts,
        CancellationToken cancellationToken)
    {
        using var processor = performance.EnterEventProcessor();
        var total = Stopwatch.StartNew();
        if (evidence.Enabled)
            await evidence.ReachAsync("before_guarded_start", claimed.EventId, claimed.OwnerId, cancellationToken);
        var startTimer = Stopwatch.StartNew();
        var started = await GuardedStartAsync(claimed, leaseDuration, maximumAttempts, cancellationToken);
        performance.Record("guarded_start", startTimer);
        if (started is null)
        {
            performance.Record("event_total", total);
            return;
        }
        if (evidence.Enabled)
            await evidence.ReachAsync("after_guarded_start", claimed.EventId, claimed.OwnerId, cancellationToken);
        try
        {
            if (evidence.Enabled)
                await evidence.ReachAsync("before_materialization", claimed.EventId, claimed.OwnerId, cancellationToken);
            var timer = Stopwatch.StartNew();
            await MaterializeAsync(claimed, started, cancellationToken);
            timer.Stop();
            telemetry.RecordMaterialization(started.EventType, timer.Elapsed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (NotificationContractException contract)
        {
            await FailAsync(claimed, started.EventType, started.AttemptCount,
                contract.ErrorCode, permanent: true, retrySchedule, maximumAttempts, CancellationToken.None);
        }
        catch (Exception exception) when (exception is NpgsqlException or DbUpdateException or TimeoutException)
        {
            await FailAsync(claimed, started.EventType, started.AttemptCount,
                "TRANSIENT_DATABASE", permanent: false, retrySchedule, maximumAttempts, CancellationToken.None);
        }
        catch (Exception)
        {
            await FailAsync(claimed, started.EventType, started.AttemptCount,
                "INTEGRITY_CONFLICT", permanent: true, retrySchedule, maximumAttempts, CancellationToken.None);
        }
        finally
        {
            performance.Record("event_total", total);
            performance.EventHandled();
        }
    }

    public async Task ProcessClaimedLaneAsync(
        IReadOnlyList<ClaimedNotificationEvent> claimed,
        TimeSpan leaseDuration,
        IReadOnlyList<TimeSpan> retrySchedule,
        int maximumAttempts,
        CancellationToken cancellationToken,
        bool keepConnectionOpen = false)
    {
        if (claimed.Count == 0) return;
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            foreach (var item in claimed)
                await ProcessClaimedAsync(item, leaseDuration, retrySchedule, maximumAttempts, cancellationToken);
        }
        catch
        {
            if (keepConnectionOpen && db.Database.GetDbConnection().State != ConnectionState.Closed)
                await db.Database.CloseConnectionAsync();
            throw;
        }
        finally
        {
            if (!keepConnectionOpen)
                await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<StartedEvent?> GuardedStartAsync(
        ClaimedNotificationEvent claimed,
        TimeSpan leaseDuration,
        int maximumAttempts,
        CancellationToken cancellationToken)
    {
        var now = UtcNow();
        const string sql = """
            UPDATE notification_outbox_events
            SET attempt_count = attempt_count + 1,
                locked_until = @locked_until
            WHERE id = @event_id
              AND locked_by = @owner_id
              AND locked_until > @now
              AND processed_at IS NULL
              AND dead_lettered_at IS NULL
              AND attempt_count < @maximum_attempts
            RETURNING id AS "EventId", event_type AS "EventTypeWire",
                      attempt_count AS "AttemptCount", schema_version AS "SchemaVersion",
                      occurred_at AS "OccurredAt", actor_user_id AS "ActorUserId",
                      recipient_user_id AS "RecipientUserId", target_type AS "TargetTypeWire",
                      target_id AS "TargetId", source_aggregate_type AS "SourceAggregateTypeWire",
                      source_aggregate_id AS "SourceAggregateId",
                      source_aggregate_version AS "SourceAggregateVersion",
                      deduplication_key AS "DeduplicationKey", payload::text AS "Payload"
            """;
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.Add(new NpgsqlParameter<Guid>("event_id", claimed.EventId));
            command.Parameters.Add(new NpgsqlParameter<Guid>("owner_id", claimed.OwnerId));
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("now", now));
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>("locked_until", now.Add(leaseDuration)));
            command.Parameters.Add(new NpgsqlParameter<int>("maximum_attempts", maximumAttempts));
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) return null;
            return new StartedEvent(
                reader.GetGuid(0),
                NotificationWireNames.EventType(reader.GetString(1)),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetFieldValue<DateTimeOffset>(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetGuid(6),
                NotificationWireNames.TargetType(reader.GetString(7)),
                reader.GetGuid(8),
                NotificationWireNames.SourceAggregateType(reader.GetString(9)),
                reader.GetGuid(10),
                reader.GetInt32(11),
                reader.GetFieldValue<byte[]>(12),
                reader.GetString(13));
        }
        finally
        {
            if (closeConnection) await connection.CloseAsync();
        }
    }

    private async Task MaterializeAsync(
        ClaimedNotificationEvent claimed,
        StartedEvent started,
        CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var deserializeTimer = Stopwatch.StartNew();
        var projection = NotificationEventSerializer.Deserialize(started.EventType, started.SchemaVersion, started.Payload);
        performance.Record("payload_validate", deserializeTimer);
        var connectionTimer = Stopwatch.StartNew();
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection) await connection.OpenAsync(cancellationToken);
        performance.Record("connection_acquire", connectionTimer);
        try
        {
            var lockCommand = new NpgsqlBatchCommand("""
                WITH ordered_users AS MATERIALIZED (
                    SELECT user_id
                    FROM (VALUES (@actor_user_id), (@recipient_user_id)) AS candidates(user_id)
                    WHERE user_id IS NOT NULL
                    GROUP BY user_id
                    ORDER BY user_id
                )
                SELECT pg_advisory_xact_lock(hashtextextended('notifications-user:' || user_id::text, 0))
                FROM ordered_users
                """);
            lockCommand.Parameters.Add(NullableUuid("actor_user_id", started.ActorUserId));
            lockCommand.Parameters.Add(new NpgsqlParameter<Guid>("recipient_user_id", started.RecipientUserId));

            if (evidence.Enabled)
            {
                await MaterializeWithEvidenceAsync(
                    connection, lockCommand, claimed, started, projection, now, cancellationToken);
                return;
            }

            var materializeCommand = new NpgsqlBatchCommand(MaterializeSql);
            AddMaterializationParameters(materializeCommand.Parameters, claimed, started, projection, now);
            await using var batch = new NpgsqlBatch(connection);
            batch.BatchCommands.Add(new NpgsqlBatchCommand("BEGIN ISOLATION LEVEL READ COMMITTED"));
            batch.BatchCommands.Add(lockCommand);
            batch.BatchCommands.Add(materializeCommand);
            batch.BatchCommands.Add(new NpgsqlBatchCommand("COMMIT"));

            var atomicTimer = Stopwatch.StartNew();
            MaterializationRow? result = null;
            try
            {
                await using var reader = await batch.ExecuteReaderAsync(cancellationToken);
                do
                {
                    if (reader.FieldCount == 4 && reader.GetName(0) == "EventTypeWire" &&
                        await reader.ReadAsync(cancellationToken))
                        result = new MaterializationRow(
                            reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3));
                    while (await reader.ReadAsync(cancellationToken)) { }
                } while (await reader.NextResultAsync(cancellationToken));
            }
            catch
            {
                await using var rollback = new NpgsqlCommand("ROLLBACK", connection);
                await rollback.ExecuteNonQueryAsync(CancellationToken.None);
                throw;
            }
            performance.Record("materialization_transaction", atomicTimer);
            RecordMaterializationResult(result);
        }
        finally
        {
            if (closeConnection) await connection.CloseAsync();
        }
    }

    private void RecordMaterializationResult(MaterializationRow? result)
    {
        if (result is null) return;
        if (result.Status == "CONFLICT")
            throw new NotificationContractException("INTEGRITY_CONFLICT");

        var eventType = NotificationWireNames.EventType(result.EventTypeWire);
        if (result.Duplicate) telemetry.RecordDuplicate(eventType);
        var outcome = result.Status == "SUPPRESSED"
            ? NotificationProcessingOutcome.Suppressed
            : NotificationProcessingOutcome.Materialized;
        if (outcome == NotificationProcessingOutcome.Suppressed)
            telemetry.RecordSuppression(eventType, result.Reason);
        telemetry.RecordProcessed(eventType, outcome);
    }

    private async Task MaterializeWithEvidenceAsync(
        NpgsqlConnection connection,
        NpgsqlBatchCommand lockTemplate,
        ClaimedNotificationEvent claimed,
        StartedEvent started,
        MaterializedNotificationData projection,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            await using (var lockCommand = new NpgsqlCommand(lockTemplate.CommandText, connection, transaction))
            {
                foreach (NpgsqlParameter parameter in lockTemplate.Parameters)
                    lockCommand.Parameters.Add(new NpgsqlParameter(parameter.ParameterName, parameter.NpgsqlDbType)
                        { Value = parameter.Value });
                await lockCommand.ExecuteNonQueryAsync(cancellationToken);
            }
            await evidence.ReachAsync("after_advisory_lock", claimed.EventId, claimed.OwnerId, cancellationToken);
            await evidence.ReachAsync("before_atomic_materialization", claimed.EventId, claimed.OwnerId, cancellationToken);

            MaterializationRow? result;
            await using (var command = new NpgsqlCommand(MaterializeSql, connection, transaction))
            {
                AddMaterializationParameters(command.Parameters, claimed, started, projection, now);
                await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken);
                result = await reader.ReadAsync(cancellationToken)
                    ? new MaterializationRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3))
                    : null;
            }
            await evidence.ReachAsync(
                "after_atomic_materialization_before_commit", claimed.EventId, claimed.OwnerId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await evidence.ReachAsync("after_materialization_commit", claimed.EventId, claimed.OwnerId, cancellationToken);
            RecordMaterializationResult(result);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task FailAsync(
        ClaimedNotificationEvent claimed,
        NotificationEventType eventType,
        int attempt,
        string errorCode,
        bool permanent,
        IReadOnlyList<TimeSpan> retrySchedule,
        int maximumAttempts,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var now = UtcNow();
        if (NotificationRetryPolicy.MustDeadLetter(attempt, permanent, maximumAttempts))
        {
            if (evidence.Enabled)
                await evidence.ReachAsync("before_dead_letter_transition", claimed.EventId, claimed.OwnerId, cancellationToken);
            var affected = await db.NotificationOutboxEvents
                .Where(item => item.Id == claimed.EventId && item.LockedBy == claimed.OwnerId &&
                               item.ProcessedAt == null && item.DeadLetteredAt == null)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.DeadLetteredAt, now)
                    .SetProperty(item => item.LastErrorCode, errorCode)
                    .SetProperty(item => item.LastErrorAt, now)
                    .SetProperty(item => item.LockedBy, (Guid?)null)
                    .SetProperty(item => item.LockedUntil, (DateTimeOffset?)null), cancellationToken);
            if (affected > 0) telemetry.RecordDeadLetter(eventType, errorCode);
            if (evidence.Enabled)
                await evidence.ReachAsync("after_dead_letter_transition", claimed.EventId, claimed.OwnerId, cancellationToken);
            return;
        }

        if (evidence.Enabled)
            await evidence.ReachAsync("before_retry_transition", claimed.EventId, claimed.OwnerId, cancellationToken);
        var delay = NotificationRetryPolicy.DelayAfterFailedAttempt(attempt, retrySchedule, maximumAttempts);
        var retried = await db.NotificationOutboxEvents
            .Where(item => item.Id == claimed.EventId && item.LockedBy == claimed.OwnerId &&
                           item.ProcessedAt == null && item.DeadLetteredAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.AvailableAt, now.Add(delay))
                .SetProperty(item => item.LastErrorCode, errorCode)
                .SetProperty(item => item.LastErrorAt, now)
                .SetProperty(item => item.LockedBy, (Guid?)null)
                .SetProperty(item => item.LockedUntil, (DateTimeOffset?)null), cancellationToken);
        if (retried > 0) telemetry.RecordRetry(eventType, attempt);
        if (evidence.Enabled)
            await evidence.ReachAsync("after_retry_transition", claimed.EventId, claimed.OwnerId, cancellationToken);
    }

    private static void AddMaterializationParameters(
        NpgsqlParameterCollection parameters,
        ClaimedNotificationEvent claimed,
        StartedEvent started,
        MaterializedNotificationData projection,
        DateTimeOffset now)
    {
        parameters.Add(new NpgsqlParameter<Guid>("event_id", claimed.EventId));
        parameters.Add(new NpgsqlParameter<Guid>("owner_id", claimed.OwnerId));
        parameters.Add(new NpgsqlParameter<DateTimeOffset>("now", now));
        parameters.Add(new NpgsqlParameter<string>("event_type", NotificationWireNames.EventType(started.EventType)));
        parameters.Add(new NpgsqlParameter<int>("schema_version", started.SchemaVersion));
        parameters.Add(new NpgsqlParameter<DateTimeOffset>("occurred_at", started.OccurredAt));
        parameters.Add(new NpgsqlParameter<Guid>("recipient_user_id", started.RecipientUserId));
        parameters.Add(new NpgsqlParameter<string>("target_type", NotificationWireNames.TargetType(started.TargetType)));
        parameters.Add(new NpgsqlParameter<Guid>("target_id", started.TargetId));
        parameters.Add(new NpgsqlParameter<string>("aggregate_type", NotificationWireNames.SourceAggregateType(started.SourceAggregateType)));
        parameters.Add(new NpgsqlParameter<Guid>("aggregate_id", started.SourceAggregateId));
        parameters.Add(new NpgsqlParameter<long>("aggregate_version", started.SourceAggregateVersion));
        parameters.Add(new NpgsqlParameter<byte[]>("deduplication_key", started.DeduplicationKey));
        parameters.Add(new NpgsqlParameter<string>("payload", started.Payload));
        parameters.Add(new NpgsqlParameter<Guid>("notification_id", Guid.NewGuid()));
        parameters.Add(NullableText("target_title", projection.TargetTitle, 200));
        parameters.Add(NullableText("target_route", projection.TargetRoute, 512));
        parameters.Add(NullableText("outcome_code",
            projection.Outcome.HasValue ? NotificationWireNames.Outcome(projection.Outcome.Value) : null, 20));
    }

    private static NpgsqlParameter NullableUuid(string name, Guid? value) =>
        new(name, NpgsqlDbType.Uuid) { Value = value.HasValue ? value.Value : DBNull.Value };

    private static NpgsqlParameter NullableText(string name, string? value, int size) =>
        new(name, NpgsqlDbType.Varchar, size) { Value = value is null ? DBNull.Value : value };

    private DateTimeOffset UtcNow()
    {
        var value = clock.GetUtcNow();
        return value.Offset == TimeSpan.Zero ? value : value.ToUniversalTime();
    }

    private sealed class ClaimRow
    {
        public Guid EventId { get; set; }
        public Guid OwnerId { get; set; }
        public Guid? ActorUserId { get; set; }
        public Guid RecipientUserId { get; set; }
    }

    private sealed class StartRow
    {
        public Guid EventId { get; set; }
        public string EventTypeWire { get; set; } = string.Empty;
        public int AttemptCount { get; set; }
        public int SchemaVersion { get; set; }
        public DateTimeOffset OccurredAt { get; set; }
        public Guid? ActorUserId { get; set; }
        public Guid RecipientUserId { get; set; }
        public string TargetTypeWire { get; set; } = string.Empty;
        public Guid TargetId { get; set; }
        public string SourceAggregateTypeWire { get; set; } = string.Empty;
        public Guid SourceAggregateId { get; set; }
        public long SourceAggregateVersion { get; set; }
        public byte[] DeduplicationKey { get; set; } = [];
        public string Payload { get; set; } = string.Empty;
    }

    private sealed record StartedEvent(
        Guid EventId,
        NotificationEventType EventType,
        int AttemptCount,
        int SchemaVersion,
        DateTimeOffset OccurredAt,
        Guid? ActorUserId,
        Guid RecipientUserId,
        NotificationTargetType TargetType,
        Guid TargetId,
        NotificationSourceAggregateType SourceAggregateType,
        Guid SourceAggregateId,
        long SourceAggregateVersion,
        byte[] DeduplicationKey,
        string Payload);

    private sealed record MaterializationRow(
        string EventTypeWire,
        string Status,
        string Reason,
        bool Duplicate);

    private const string MaterializeSql = """
        WITH current_event AS MATERIALIZED (
            SELECT item.*
            FROM notification_outbox_events item
            WHERE item.id = @event_id
              AND item.locked_by = @owner_id
              AND item.locked_until > clock_timestamp()
              AND item.processed_at IS NULL
              AND item.dead_lettered_at IS NULL
              AND item.event_type = @event_type
              AND item.schema_version = @schema_version
              AND item.occurred_at = @occurred_at
              AND item.recipient_user_id = @recipient_user_id
              AND item.target_type = @target_type
              AND item.target_id = @target_id
              AND item.source_aggregate_type = @aggregate_type
              AND item.source_aggregate_id = @aggregate_id
              AND item.source_aggregate_version = @aggregate_version
              AND item.deduplication_key = @deduplication_key
              AND item.payload = @payload::jsonb
            FOR UPDATE
        ), matching AS MATERIALIZED (
            SELECT notification.*
            FROM notifications notification
            CROSS JOIN current_event item
            WHERE notification.source_event_id = item.id
               OR (notification.recipient_user_id = item.recipient_user_id
                   AND notification.deduplication_key = item.deduplication_key)
        ), evaluated AS MATERIALIZED (
            SELECT item.*,
                   EXISTS (
                       SELECT 1 FROM users recipient
                       WHERE recipient.id = item.recipient_user_id
                         AND recipient.status = 'Active'
                         AND recipient.deleted_at IS NULL
                   ) AS recipient_eligible,
                   COALESCE((item.event_type IN (
                       'COMMENT_REPLY_CREATED', 'COMMENT_LIKE_CREATED',
                       'CREATOR_CONTENT_COMMENT_CREATED', 'CREATOR_FOLLOW_CREATED')
                    AND item.actor_user_id = item.recipient_user_id), FALSE) AS self_suppressed,
                   EXISTS (SELECT 1 FROM matching) AS matching_exists,
                   EXISTS (
                       SELECT 1 FROM matching notification
                       WHERE notification.recipient_user_id <> item.recipient_user_id
                          OR notification.type <> item.event_type
                          OR notification.target_type <> item.target_type
                          OR notification.target_id <> item.target_id
                          OR notification.deduplication_key <> item.deduplication_key
                   ) AS integrity_conflict
            FROM current_event item
        ), inserted AS (
            INSERT INTO notifications (
                id, recipient_user_id, type, actor_user_id, actor_display_snapshot,
                target_type, target_id, target_title_snapshot, target_route_snapshot,
                outcome_code, created_at, read_at, source_event_id, deduplication_key)
            SELECT @notification_id, item.recipient_user_id, item.event_type,
                   item.actor_user_id, item.actor_display_snapshot, item.target_type,
                   item.target_id, @target_title, @target_route, @outcome_code,
                   item.occurred_at, NULL, item.id, item.deduplication_key
            FROM evaluated item
            WHERE item.recipient_eligible
              AND NOT item.self_suppressed
              AND NOT item.matching_exists
              AND NOT item.integrity_conflict
            ON CONFLICT DO NOTHING
            RETURNING id
        ), decision AS MATERIALIZED (
            SELECT item.id, item.event_type,
                   CASE
                       WHEN NOT item.recipient_eligible THEN 'SUPPRESSED'
                       WHEN item.self_suppressed THEN 'SUPPRESSED'
                       WHEN item.integrity_conflict THEN 'CONFLICT'
                       WHEN item.matching_exists THEN 'MATERIALIZED'
                       WHEN EXISTS (SELECT 1 FROM inserted) THEN 'MATERIALIZED'
                       ELSE 'CONFLICT'
                   END AS status,
                   CASE
                       WHEN NOT item.recipient_eligible THEN 'recipient'
                       WHEN item.self_suppressed THEN 'self'
                       WHEN item.integrity_conflict THEN 'integrity'
                       WHEN item.matching_exists THEN 'duplicate'
                       WHEN EXISTS (SELECT 1 FROM inserted) THEN 'inserted'
                       ELSE 'integrity'
                   END AS reason,
                   item.matching_exists AND NOT item.integrity_conflict AS duplicate
            FROM evaluated item
        ), completed AS (
            UPDATE notification_outbox_events item
            SET processed_at = @now,
                processing_outcome = decision.status,
                dead_lettered_at = NULL,
                last_error_code = NULL,
                last_error_at = NULL,
                locked_by = NULL,
                locked_until = NULL
            FROM decision
            WHERE item.id = decision.id
              AND item.locked_by = @owner_id
              AND decision.status <> 'CONFLICT'
            RETURNING item.id
        )
        SELECT decision.event_type AS "EventTypeWire",
               decision.status AS "Status",
               decision.reason AS "Reason",
               decision.duplicate AS "Duplicate"
        FROM decision
        WHERE decision.status = 'CONFLICT'
           OR EXISTS (SELECT 1 FROM completed WHERE completed.id = decision.id)
        """;
}

internal sealed class NotificationWorkerHostedService(
    IServiceScopeFactory scopes,
    IOptions<NotificationWorkerOptions> configured,
    INotificationTelemetry telemetry,
    TimeProvider clock,
    ILogger<NotificationWorkerHostedService> logger,
    NotificationWorkerPerformanceDiagnostics performance) : BackgroundService
{
    private readonly Guid _ownerId = Guid.NewGuid();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = configured.Value;
        if (!options.Enabled) return;
        var lease = TimeSpan.FromSeconds(options.LeaseSeconds);
        var retry = options.RetryDelaySeconds.Select(seconds => TimeSpan.FromSeconds(seconds)).ToArray();
        var laneScopes = new AsyncServiceScope[options.Concurrency];
        for (var lane = 0; lane < laneScopes.Length; lane++)
        {
            var scopeTimer = Stopwatch.StartNew();
            laneScopes[lane] = scopes.CreateAsyncScope();
            performance.Record("lane_scope_create", scopeTimer);
        }
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    IReadOnlyList<ClaimedNotificationEvent> claimed;
                    await using (var scope = scopes.CreateAsyncScope())
                        claimed = await scope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                            .ClaimAsync(_ownerId, options.BatchSize, lease, options.MaximumAttempts, stoppingToken);
                    if (claimed.Count == 0)
                    {
                        var jitter = Random.Shared.Next(0, Math.Max(1, options.PollIntervalMilliseconds / 5));
                        await Task.Delay(TimeSpan.FromMilliseconds(options.PollIntervalMilliseconds + jitter), clock, stoppingToken);
                        continue;
                    }

                    var timer = Stopwatch.StartNew();
                    using var renewalStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    var renewal = RenewAsync(claimed, lease, TimeSpan.FromSeconds(options.RenewalSeconds), renewalStop.Token);
                    try
                    {
                        var laneCount = Math.Min(options.Concurrency, claimed.Count);
                        var laneItems = Enumerable.Range(0, laneCount)
                            .Select(_ => new List<ClaimedNotificationEvent>((claimed.Count + laneCount - 1) / laneCount))
                            .ToArray();
                        foreach (var recipientGroup in claimed.GroupBy(item => item.RecipientUserId)
                                     .OrderByDescending(group => group.Count()))
                        {
                            var destination = laneItems
                                .Select((items, index) => new { items.Count, Index = index })
                                .OrderBy(candidate => candidate.Count)
                                .ThenBy(candidate => candidate.Index)
                                .First().Index;
                            laneItems[destination].AddRange(recipientGroup);
                        }
                        var lanes = Enumerable.Range(0, laneCount).Select(lane =>
                        {
                            var store = laneScopes[lane].ServiceProvider
                                .GetRequiredService<INotificationWorkerStore>();
                            return store.ProcessClaimedLaneAsync(
                                laneItems[lane], lease, retry, options.MaximumAttempts,
                                stoppingToken, keepConnectionOpen: true);
                        });
                        await Task.WhenAll(lanes);
                    }
                    finally
                    {
                        renewalStop.Cancel();
                        try { await renewal; } catch (OperationCanceledException) { }
                    }
                    timer.Stop();
                    telemetry.RecordWorkerBatch(claimed.Count, timer.Elapsed);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception)
                {
                    logger.LogWarning("Notifications worker cycle failed with classification {Classification}.", "DATABASE_UNAVAILABLE");
                    await Task.Delay(TimeSpan.FromMilliseconds(configured.Value.PollIntervalMilliseconds), clock, stoppingToken);
                }
            }
        }
        finally
        {
            foreach (var scope in laneScopes)
                await scope.DisposeAsync();
        }
    }

    private async Task RenewAsync(
        IReadOnlyList<ClaimedNotificationEvent> claimed,
        TimeSpan lease,
        TimeSpan interval,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(interval, clock, cancellationToken);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<INotificationWorkerStore>()
                .RenewLeasesAsync(_ownerId, claimed.Select(item => item.EventId).ToArray(), lease, cancellationToken);
        }
    }
}
