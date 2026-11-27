using SmartX.Api.Models;

// Two-lane ingestion pipeline (IIE, 2026):
//   Queue<T>          : normal telemetry, strictly First-In-First-Out.
//   PriorityQueue<T,P>: critical alerts, always drained before the
//                         standard queue so they never wait behind normal
//                         readings.
// The HTTP endpoints only enqueue and return straight away; the
// TelemetryProcessor background service does the actual work.

namespace SmartX.Api.Services;

public sealed class TelemetryPipeline
{
    // FIFO queue for standard packets - Enqueue/Dequeue are O(1)
    // (Microsoft Docs, 2026a).
    private readonly Queue<TelemetryEnvelope> _standard = new();

    // Min-heap priority queue. The comparer makes the MOST urgent packet
    // come out first, and uses the arrival sequence to break ties so equal
    // alerts keep their order. Enqueue/Dequeue are O(log n)
    // (Microsoft Docs, 2026b; Sedgewick and Wayne, 2011).
    private readonly PriorityQueue<TelemetryEnvelope, (double Urgency, long Sequence)> _priority =
        new(Comparer<(double Urgency, long Sequence)>.Create((a, b) =>
        {
            int byUrgency = b.Urgency.CompareTo(a.Urgency);   // higher urgency first
            return byUrgency != 0 ? byUrgency : a.Sequence.CompareTo(b.Sequence);
        }));

    // Recently processed packets for the dashboard. A Queue<T> used as a
    // fixed-size rolling window: when full, the oldest entry is dropped.
    private readonly Queue<ProcessedPacket> _recent = new();
    private const int RecentCapacity = 200;

    private readonly object _gate = new();

    // Counts how many packets are waiting so the processor can sleep until
    // there is work instead of spinning (Microsoft Docs, 2026c).
    private readonly SemaphoreSlim _available = new(0);

    private readonly int _maxStandardDepth;
    private long _sequence;
    private long _standardEnqueued, _priorityEnqueued, _processed, _bypassed, _rejected;
    private int _peakStandardDepth;
    private double _standardWaitTotalMs, _priorityWaitTotalMs;
    private long _standardProcessed, _priorityProcessed;

    public TelemetryPipeline(int maxStandardDepth = 50_000)
    {
        _maxStandardDepth = maxStandardDepth;
    }

    // Classifies and enqueues a packet. Returns the lane it went into, or
    // null if the standard queue is full (back-pressure so a flood of
    // packets cannot exhaust the gateway's memory).
    public QueueLane? Enqueue(TelemetryEnvelope env)
    {
        AlertClassifier.Classify(env);

        lock (_gate)
        {
            env.Sequence = ++_sequence;
            env.EnqueuedAt = DateTime.UtcNow;

            if (env.Severity == AlertSeverity.Critical)
            {
                env.Lane = QueueLane.Priority;
                _priority.Enqueue(env, (env.Urgency, env.Sequence));
                _priorityEnqueued++;
            }
            else
            {
                if (_standard.Count >= _maxStandardDepth)
                {
                    _rejected++;
                    return null;
                }

                env.Lane = QueueLane.Standard;
                _standard.Enqueue(env);
                _standardEnqueued++;
                _peakStandardDepth = Math.Max(_peakStandardDepth, _standard.Count);
            }
        }

        _available.Release();
        return env.Lane;
    }

    // Waits for the next packet. The priority queue is ALWAYS checked first,
    // which is what lets a critical alert bypass everything in the standard
    // queue (IIE, 2026).
    public async Task<TelemetryEnvelope> DequeueAsync(CancellationToken ct)
    {
        await _available.WaitAsync(ct);

        lock (_gate)
        {
            if (_priority.TryDequeue(out var critical, out _))
            {
                critical.JumpedAhead = _standard.Count;
                if (_standard.Count > 0)
                    _bypassed++;
                return critical;
            }

            return _standard.Dequeue();
        }
    }

    public int StandardDepth { get { lock (_gate) return _standard.Count; } }
    public int PriorityDepth { get { lock (_gate) return _priority.Count; } }

    // Called by the processor once a packet has been handled.
    public void MarkProcessed(TelemetryEnvelope env)
    {
        var now = DateTime.UtcNow;
        double waitMs = (now - env.EnqueuedAt).TotalMilliseconds;

        lock (_gate)
        {
            _processed++;
            if (env.Lane == QueueLane.Priority)
            {
                _priorityProcessed++;
                _priorityWaitTotalMs += waitMs;
            }
            else
            {
                _standardProcessed++;
                _standardWaitTotalMs += waitMs;
            }

            _recent.Enqueue(new ProcessedPacket(
                env.Sequence, env.DeviceId, env.SensorType, env.RawValue, env.Unit,
                env.Severity, env.AlertReason, env.Lane, env.JumpedAhead,
                Math.Round(waitMs, 1), env.Timestamp, now));

            if (_recent.Count > RecentCapacity)
                _recent.Dequeue();
        }
    }

    // Newest first.
    public List<ProcessedPacket> GetRecent(int count)
    {
        lock (_gate)
        {
            return _recent.Reverse().Take(Math.Clamp(count, 1, RecentCapacity)).ToList();
        }
    }

    public PipelineStats GetStats()
    {
        lock (_gate)
        {
            return new PipelineStats(
                _standard.Count,
                _priority.Count,
                _standardEnqueued,
                _priorityEnqueued,
                _processed,
                _bypassed,
                _rejected,
                _peakStandardDepth,
                _standardProcessed == 0 ? 0 : Math.Round(_standardWaitTotalMs / _standardProcessed, 1),
                _priorityProcessed == 0 ? 0 : Math.Round(_priorityWaitTotalMs / _priorityProcessed, 1));
        }
    }
}

public sealed record PipelineStats(
    int StandardDepth,
    int PriorityDepth,
    long StandardEnqueued,
    long PriorityEnqueued,
    long Processed,
    long CriticalBypasses,
    long Rejected,
    int PeakStandardDepth,
    double AvgStandardWaitMs,
    double AvgPriorityWaitMs);

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026a. Queue<T> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.queue-1> [Accessed 19 October 2026].

Microsoft Docs, 2026b. PriorityQueue<TElement,TPriority> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.priorityqueue-2> [Accessed 19 October 2026].

Microsoft Docs, 2026c. SemaphoreSlim class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.threading.semaphoreslim> [Accessed 19 October 2026].

Sedgewick, R. and Wayne, K., 2011. Algorithms. 4th ed. Boston: Addison-Wesley.
*/
