using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Npgsql;

namespace NovelVerse.Infrastructure.Notifications;

internal sealed class NotificationProcessEvidenceOptions
{
    public const string SectionName = "Notifications:ProcessEvidence";
    public bool Enabled { get; set; }
    public string RunId { get; set; } = string.Empty;
    public string ProcessLabel { get; set; } = string.Empty;
    public string[] BarrierStages { get; set; } = [];
    public int BarrierTimeoutSeconds { get; set; } = 30;
}

internal sealed class NotificationSqlEvidenceInterceptor(
    IOptions<NotificationProcessEvidenceOptions> configured,
    string connectionString) : DbCommandInterceptor
{
    private readonly NotificationProcessEvidenceOptions _options = configured.Value;
    private readonly string _connectionString = connectionString;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await RecordAsync(Classify(command.CommandText), cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await RecordAsync(Classify(command.CommandText), cancellationToken);
        return result;
    }

    private async Task RecordAsync(string? operation, CancellationToken cancellationToken)
    {
        if (!_options.Enabled || operation is null) return;
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO notification_sql_evidence (run_id, process_label, operation, command_count)
            VALUES (@run_id, @process_label, @operation, 1)
            ON CONFLICT (run_id, process_label, operation)
            DO UPDATE SET command_count = notification_sql_evidence.command_count + 1
            """, connection);
        command.Parameters.AddWithValue("run_id", _options.RunId);
        command.Parameters.AddWithValue("process_label", _options.ProcessLabel);
        command.Parameters.AddWithValue("operation", operation);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string? Classify(string sql)
    {
        if (!sql.Contains("notifications", StringComparison.OrdinalIgnoreCase)) return null;
        if (sql.Contains("UPDATE notifications", StringComparison.OrdinalIgnoreCase))
            return sql.Contains("created_at", StringComparison.OrdinalIgnoreCase) ? "mark_all" : "mark_one";
        if (sql.Contains("FROM notifications", StringComparison.OrdinalIgnoreCase))
            return sql.Contains("count", StringComparison.OrdinalIgnoreCase) ? "unread" : "feed";
        return null;
    }
}

internal sealed partial class NotificationProcessEvidenceOptionsValidator
    : IValidateOptions<NotificationProcessEvidenceOptions>
{
    [GeneratedRegex("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeLabel();

    public ValidateOptionsResult Validate(string? name, NotificationProcessEvidenceOptions options)
    {
        if (!options.Enabled) return ValidateOptionsResult.Success;
        if (!SafeLabel().IsMatch(options.RunId) || !SafeLabel().IsMatch(options.ProcessLabel) ||
            options.BarrierTimeoutSeconds is < 1 or > 120 ||
            options.BarrierStages.Length > 16 ||
            options.BarrierStages.Any(stage => !SafeLabel().IsMatch(stage)))
            return ValidateOptionsResult.Fail(
                "Notifications process evidence configuration must use bounded safe test labels.");
        return ValidateOptionsResult.Success;
    }
}

internal interface INotificationProcessEvidence
{
    bool Enabled { get; }
    Task ReachAsync(string stage, Guid eventId, Guid ownerId, CancellationToken cancellationToken);
}

internal sealed class NotificationProcessEvidence(
    IOptions<NotificationProcessEvidenceOptions> configured,
    string connectionString) : INotificationProcessEvidence
{
    private readonly NotificationProcessEvidenceOptions _options = configured.Value;
    private readonly HashSet<string> _barriers = configured.Value.BarrierStages
        .ToHashSet(StringComparer.Ordinal);
    private readonly string _connectionString = connectionString;

    public bool Enabled => _options.Enabled;

    public async Task ReachAsync(
        string stage,
        Guid eventId,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        if (!Enabled) return;
        if (!KnownStages.Contains(stage))
            throw new InvalidOperationException("Unknown Notifications process-evidence stage.");

        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using (var record = new NpgsqlCommand("""
            INSERT INTO notification_process_evidence
                (run_id, process_label, stage, event_id, owner_id, reached_at, released)
            VALUES (@run_id, @process_label, @stage, @event_id, @owner_id,
                    statement_timestamp(), FALSE)
            ON CONFLICT (run_id, process_label, stage, event_id)
            DO UPDATE SET owner_id = EXCLUDED.owner_id,
                          reached_at = EXCLUDED.reached_at,
                          released = FALSE
            """, connection))
        {
            record.Parameters.AddWithValue("run_id", _options.RunId);
            record.Parameters.AddWithValue("process_label", _options.ProcessLabel);
            record.Parameters.AddWithValue("stage", stage);
            record.Parameters.AddWithValue("event_id", eventId);
            record.Parameters.AddWithValue("owner_id", ownerId);
            await record.ExecuteNonQueryAsync(cancellationToken);
        }

        if (!_barriers.Contains(stage)) return;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(_options.BarrierTimeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await using var released = new NpgsqlCommand("""
                SELECT released
                FROM notification_process_evidence
                WHERE run_id = @run_id AND process_label = @process_label
                  AND stage = @stage AND event_id = @event_id
                """, connection);
            released.Parameters.AddWithValue("run_id", _options.RunId);
            released.Parameters.AddWithValue("process_label", _options.ProcessLabel);
            released.Parameters.AddWithValue("stage", stage);
            released.Parameters.AddWithValue("event_id", eventId);
            if (await released.ExecuteScalarAsync(cancellationToken) is true) return;
            await Task.Delay(10, cancellationToken);
        }
        throw new TimeoutException("Notifications process-evidence barrier timed out.");
    }

    private static readonly HashSet<string> KnownStages = new(StringComparer.Ordinal)
    {
        "before_claim_commit", "after_claim_commit", "before_guarded_start",
        "after_guarded_start", "before_materialization", "after_advisory_lock",
        "before_atomic_materialization", "after_atomic_materialization_before_commit",
        "after_materialization_commit", "before_retry_transition", "after_retry_transition",
        "before_dead_letter_transition", "after_dead_letter_transition"
    };
}
