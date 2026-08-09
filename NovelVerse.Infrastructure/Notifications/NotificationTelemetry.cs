using System.Diagnostics.Metrics;
using NovelVerse.Application.Features.Notifications;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Infrastructure.Notifications;

public sealed class NotificationTelemetry : INotificationTelemetry, IDisposable
{
    private readonly Meter _meter = new("NovelVerse.Notifications", "1.0.0");
    private readonly Counter<long> _processed;
    private readonly Counter<long> _retries;
    private readonly Counter<long> _deadLetters;
    private readonly Counter<long> _duplicates;
    private readonly Counter<long> _suppressions;
    private readonly Counter<long> _cursorFailures;
    private readonly Counter<long> _rateLimits;
    private readonly Counter<long> _markOne;
    private readonly Counter<long> _privacyRows;
    private readonly Counter<long> _privacyFailures;
    private readonly Counter<long> _producerOutcomes;
    private readonly Histogram<double> _materialization;
    private readonly Histogram<double> _feed;
    private readonly Histogram<double> _unread;
    private readonly Histogram<long> _responseBytes;
    private readonly Histogram<long> _markAll;
    private readonly Histogram<long> _batchSize;
    private readonly Histogram<double> _batchDuration;
    private long _pending;
    private double _oldestAge;
    private long _deadLettered;

    public NotificationTelemetry()
    {
        _processed = _meter.CreateCounter<long>("novelverse.notifications.processed");
        _retries = _meter.CreateCounter<long>("novelverse.notifications.retries");
        _deadLetters = _meter.CreateCounter<long>("novelverse.notifications.dead_letters");
        _duplicates = _meter.CreateCounter<long>("novelverse.notifications.duplicates");
        _suppressions = _meter.CreateCounter<long>("novelverse.notifications.suppressions");
        _cursorFailures = _meter.CreateCounter<long>("novelverse.notifications.cursor_failures");
        _rateLimits = _meter.CreateCounter<long>("novelverse.notifications.rate_limit_outcomes");
        _markOne = _meter.CreateCounter<long>("novelverse.notifications.mark_one_outcomes");
        _privacyRows = _meter.CreateCounter<long>("novelverse.notifications.privacy_rows");
        _privacyFailures = _meter.CreateCounter<long>("novelverse.notifications.privacy_failures");
        _producerOutcomes = _meter.CreateCounter<long>("novelverse.notifications.producer_outcomes");
        _materialization = _meter.CreateHistogram<double>("novelverse.notifications.materialization_ms");
        _feed = _meter.CreateHistogram<double>("novelverse.notifications.feed_ms");
        _unread = _meter.CreateHistogram<double>("novelverse.notifications.unread_ms");
        _responseBytes = _meter.CreateHistogram<long>("novelverse.notifications.response_bytes");
        _markAll = _meter.CreateHistogram<long>("novelverse.notifications.mark_all_rows");
        _batchSize = _meter.CreateHistogram<long>("novelverse.notifications.worker_batch_size");
        _batchDuration = _meter.CreateHistogram<double>("novelverse.notifications.worker_batch_ms");
        _meter.CreateObservableGauge("novelverse.notifications.pending", () => Interlocked.Read(ref _pending));
        _meter.CreateObservableGauge("novelverse.notifications.oldest_pending_seconds", () => Volatile.Read(ref _oldestAge));
        _meter.CreateObservableGauge("novelverse.notifications.dead_lettered", () => Interlocked.Read(ref _deadLettered));
    }

    public void RecordProcessed(NotificationEventType eventType, NotificationProcessingOutcome outcome) =>
        _processed.Add(1, Tags(eventType, NotificationWireNames.ProcessingOutcome(outcome)));
    public void RecordMaterialization(NotificationEventType eventType, TimeSpan duration) =>
        _materialization.Record(duration.TotalMilliseconds,
            new KeyValuePair<string, object?>("event_type", NotificationWireNames.EventType(eventType)));
    public void RecordRetry(NotificationEventType eventType, int attempt) =>
        _retries.Add(1, Tags(eventType, Bucket(attempt)));
    public void RecordDeadLetter(NotificationEventType eventType, string errorCode) =>
        _deadLetters.Add(1, Tags(eventType, errorCode));
    public void RecordDuplicate(NotificationEventType eventType) => _duplicates.Add(1, Tags(eventType, "duplicate"));
    public void RecordSuppression(NotificationEventType eventType, string reason) => _suppressions.Add(1, Tags(eventType, reason));
    public void RecordCursorFailure(string reason) => _cursorFailures.Add(1, new KeyValuePair<string, object?>("reason", reason));
    public void RecordRateLimit(string policy, string outcome) => _rateLimits.Add(1,
        new KeyValuePair<string, object?>("policy", policy),
        new KeyValuePair<string, object?>("outcome", outcome));
    public void RecordFeed(TimeSpan duration, int responseBytes) { _feed.Record(duration.TotalMilliseconds); _responseBytes.Record(responseBytes); }
    public void RecordUnread(TimeSpan duration) => _unread.Record(duration.TotalMilliseconds);
    public void RecordMarkOne(string outcome) => _markOne.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    public void RecordMarkAll(long affectedRows) => _markAll.Record(affectedRows);
    public void RecordPrivacy(int inboxRows, int outboxRows) => _privacyRows.Add(inboxRows + outboxRows);
    public void RecordPrivacyFailure(string operation) => _privacyFailures.Add(1,
        new KeyValuePair<string, object?>("operation", operation));
    public void RecordWorkerBatch(int size, TimeSpan duration) { _batchSize.Record(size); _batchDuration.Record(duration.TotalMilliseconds); }
    public void SetBacklog(long pending, double oldestAgeSeconds, long deadLetters)
    {
        Interlocked.Exchange(ref _pending, pending);
        Volatile.Write(ref _oldestAge, oldestAgeSeconds);
        Interlocked.Exchange(ref _deadLettered, deadLetters);
    }
    public void RecordProducer(NotificationEventType eventType, string outcome) =>
        _producerOutcomes.Add(1, Tags(eventType, outcome));
    public void Dispose() => _meter.Dispose();

    private static KeyValuePair<string, object?>[] Tags(NotificationEventType eventType, string outcome) =>
    [
        new("event_type", NotificationWireNames.EventType(eventType)),
        new("outcome", outcome)
    ];
    private static string Bucket(int attempt) => attempt switch { <= 1 => "1", <= 3 => "2_3", <= 7 => "4_7", _ => "8" };
}
