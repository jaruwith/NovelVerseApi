using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NovelVerse.Infrastructure.Notifications;

internal sealed class NotificationWorkerPerformanceDiagnostics(
    IOptions<NotificationWorkerOptions> configured,
    ILogger<NotificationWorkerPerformanceDiagnostics> logger)
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<double>> _samples = new(StringComparer.Ordinal);
    private readonly int _expectedEvents = configured.Value.PerformanceDiagnosticsEventCount;
    private int _activeEventProcessors;
    private int _maximumActiveEventProcessors;
    private int _handledEvents;
    private int _reported;

    public bool Enabled => _expectedEvents > 0;

    public IDisposable EnterEventProcessor()
    {
        if (!Enabled) return EmptyScope.Instance;
        var active = Interlocked.Increment(ref _activeEventProcessors);
        UpdateMaximum(ref _maximumActiveEventProcessors, active);
        return new ProcessorScope(this);
    }

    public void Record(string stage, TimeSpan duration)
    {
        if (!Enabled) return;
        _samples.GetOrAdd(stage, static _ => new ConcurrentQueue<double>())
            .Enqueue(duration.TotalMilliseconds);
    }

    public void Record(string stage, Stopwatch timer)
    {
        timer.Stop();
        Record(stage, timer.Elapsed);
    }

    public void EventHandled()
    {
        if (!Enabled || Interlocked.Increment(ref _handledEvents) < _expectedEvents) return;
        ReportOnce();
    }

    private void ExitEventProcessor() => Interlocked.Decrement(ref _activeEventProcessors);

    private void ReportOnce()
    {
        if (Interlocked.Exchange(ref _reported, 1) != 0) return;
        foreach (var entry in _samples.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var values = entry.Value.ToArray();
            Array.Sort(values);
            logger.LogInformation(
                "WORKER_PERF stage={Stage} samples={Samples} p50_ms={P50:F3} p95_ms={P95:F3} max_ms={Max:F3}",
                entry.Key, values.Length, Percentile(values, 0.50), Percentile(values, 0.95), values[^1]);
        }
        logger.LogInformation(
            "WORKER_PERF_CONCURRENCY handled_events={HandledEvents} active_event_processors_max={MaximumActiveEventProcessors}",
            Volatile.Read(ref _handledEvents), Volatile.Read(ref _maximumActiveEventProcessors));
    }

    private static double Percentile(double[] values, double percentile) =>
        values[Math.Max(0, (int)Math.Ceiling(percentile * values.Length) - 1)];

    private static void UpdateMaximum(ref int target, int candidate)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (candidate <= current || Interlocked.CompareExchange(ref target, candidate, current) == current) return;
        }
    }

    private sealed class ProcessorScope(NotificationWorkerPerformanceDiagnostics owner) : IDisposable
    {
        public void Dispose() => owner.ExitEventProcessor();
    }

    private sealed class EmptyScope : IDisposable
    {
        public static readonly EmptyScope Instance = new();
        public void Dispose() { }
    }
}
