using SmartX.Api.Models;
using SmartX.Api.Structures;

// Historical sensor logs (IIE, 2026).
// Each device and sensor has its own AvlTree, which keeps readings ordered
// by timestamp, so a range query skips whole subtrees instead of scanning
// every reading (Cormen et al., 2022). The dashboard can then draw a
// timeline without sorting anything.

namespace SmartX.Api.Services;

public sealed class TelemetryHistory
{
    // MAC -> sensor type -> AVL tree of (timestamp -> value)
    private readonly Dictionary<string, Dictionary<string, AvlTree>> _series =
        new(StringComparer.Ordinal);

    private readonly object _gate = new();
    private readonly int _maxPointsPerSeries;

    public TelemetryHistory(int maxPointsPerSeries = 5_000)
    {
        _maxPointsPerSeries = maxPointsPerSeries;
    }

    public void Add(TelemetryEnvelope env)
    {
        lock (_gate)
        {
            if (!_series.TryGetValue(env.DeviceId, out var bySensor))
            {
                bySensor = new Dictionary<string, AvlTree>(StringComparer.OrdinalIgnoreCase);
                _series.Add(env.DeviceId, bySensor);
            }

            if (!bySensor.TryGetValue(env.SensorType, out var timeline))
            {
                timeline = new AvlTree();
                bySensor.Add(env.SensorType, timeline);
            }

            // Keys must be unique. Two readings with the same timestamp are
            // separated by one tick (100 ns) instead of overwriting each other.
            var ts = env.Timestamp;
            while (timeline.Contains(ts))
                ts = ts.AddTicks(1);

            timeline.Add(ts, env.NumericValue);   // O(log n)

            // Cap memory: the smallest key is always the oldest reading.
            if (timeline.Count > _maxPointsPerSeries)
                timeline.RemoveOldest();
        }
    }

    // Returns the readings for a device, already in time order. 'max' keeps
    // only the most recent N points per sensor (useful for a chart).
    public Dictionary<string, List<HistoryPoint>> Query(string mac, string? sensorType, DateTime? from, DateTime? to, int? max)
    {
        var result = new Dictionary<string, List<HistoryPoint>>(StringComparer.OrdinalIgnoreCase);

        lock (_gate)
        {
            if (!_series.TryGetValue(MacKey.Normalize(mac), out var bySensor))
                return result;

            foreach (var (type, timeline) in bySensor)
            {
                if (!string.IsNullOrWhiteSpace(sensorType) &&
                    !type.Equals(sensorType, StringComparison.OrdinalIgnoreCase))
                    continue;

                var points = new List<HistoryPoint>();

                // Range() walks only the part of the tree that overlaps the
                // time window, and the results come out already sorted.
                foreach (var (ts, value) in timeline.Range(from ?? DateTime.MinValue, to ?? DateTime.MaxValue))
                    points.Add(new HistoryPoint(ts, value));

                if (max is > 0 && points.Count > max.Value)
                    points = points.GetRange(points.Count - max.Value, max.Value);

                result[type] = points;
            }
        }

        return result;
    }

    // Range query for one device and one sensor. It also returns figures that
    // show the tree is not scanning everything (IIE, 2026; Cormen et al., 2022).
    public HistoryRangeResult? RangeQuery(string mac, string sensorType, DateTime? start, DateTime? end, int limit)
    {
        lock (_gate)
        {
            if (!_series.TryGetValue(MacKey.Normalize(mac), out var bySensor)) return null;
            if (!bySensor.TryGetValue(sensorType, out var timeline)) return null;

            var found = timeline.Range(start ?? DateTime.MinValue, end ?? DateTime.MaxValue);
            int visited = timeline.NodesVisited;

            // Keep only the newest 'limit' readings.
            if (found.Count > limit)
                found = found.GetRange(found.Count - limit, limit);

            var points = found.Select(p => new HistoryPoint(p.Time, p.Value)).ToList();
            return new HistoryRangeResult(points, timeline.Count, timeline.Height, visited);
        }
    }
}

public sealed record HistoryPoint(DateTime Timestamp, double Value);

public sealed record HistoryRangeResult(List<HistoryPoint> Points, int TreeSize, int TreeHeight, int NodesVisited);

/* Reference List
Cormen, T.H., Leiserson, C.E., Rivest, R.L. and Stein, C., 2022. Introduction to Algorithms. 4th ed. Cambridge, MA: MIT Press.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/