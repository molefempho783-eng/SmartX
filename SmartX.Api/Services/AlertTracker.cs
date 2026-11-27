using SmartX.Api.Models;

// Tracks the unique alert states in the system using HashSet<T>.
// HashSet.Add returns false when the item is already present, so a sensor
// that keeps sending critical readings - or a watchdog that keeps reporting
// the same dead node - produces ONE alert, not hundreds
// (Microsoft Docs, 2026; IIE, 2026).

namespace SmartX.Api.Services;

public sealed class AlertTracker
{
    // Active faults keyed "MAC|SensorType", e.g. "24:6F:28:01:00:01|Moisture".
    private readonly HashSet<string> _activeFaults = new(StringComparer.Ordinal);

    // MACs of nodes that have stopped reporting.
    private readonly HashSet<string> _disconnected = new(StringComparer.Ordinal);

    // Unique alert categories seen so far (the sensor type, or "Offline" for a
    // disconnect) and the unique dates alerts happened on. A HashSet keeps one
    // copy of each, so the dashboard can say "3 categories on 2 days".
    private readonly HashSet<string> _alertCategories = new(StringComparer.Ordinal);
    private readonly HashSet<DateOnly> _alertDates = new();

    // Rolling log of alert events for the dashboard (newest at the back).
    private readonly Queue<AlertEvent> _events = new();
    private const int EventCapacity = 200;

    private readonly object _gate = new();
    private long _duplicatesSuppressed;

    // Raised once per NEW alert (never for suppressed duplicates). The
    // suggestion engine listens to this to learn what operators do next.
    public event Action<AlertEvent>? AlertRaised;

    // Raise or clear a fault based on a processed packet.
    public void Evaluate(TelemetryEnvelope env)
    {
        string key = $"{env.DeviceId}|{env.SensorType}";
        AlertEvent? raised = null;

        lock (_gate)
        {
            if (env.Severity == AlertSeverity.Critical)
            {
                if (_activeFaults.Add(key))
                    raised = AddEvent(env.DeviceId, env.SensorType, "FaultRaised", env.AlertReason ?? env.SensorType);
                else
                    _duplicatesSuppressed++;   // already known - ignore the repeat
            }
            else if (_activeFaults.Remove(key))
            {
                AddEvent(env.DeviceId, env.SensorType, "FaultCleared", $"{env.SensorType} back in range");
            }
        }

        // Notify outside the lock so listeners can never deadlock us.
        if (raised is not null)
            AlertRaised?.Invoke(raised);
    }

    public void MarkDisconnected(string mac)
    {
        AlertEvent? raised = null;

        lock (_gate)
        {
            if (_disconnected.Add(mac))
                raised = AddEvent(mac, null, "Disconnected", "No telemetry received within timeout");
            else
                _duplicatesSuppressed++;
        }

        if (raised is not null)
            AlertRaised?.Invoke(raised);
    }

    public void MarkReconnected(string mac)
    {
        lock (_gate)
        {
            if (_disconnected.Remove(mac))
                AddEvent(mac, null, "Reconnected", "Telemetry resumed");
        }
    }

    public bool IsDisconnected(string mac)
    {
        lock (_gate) return _disconnected.Contains(MacKey.Normalize(mac));   // O(1)
    }

    // Copy so callers can read it without holding the lock.
    public IReadOnlySet<string> GetDisconnected()
    {
        lock (_gate) return new HashSet<string>(_disconnected, StringComparer.Ordinal);
    }

    public AlertSnapshot GetSnapshot(int recentEvents = 50)
    {
        lock (_gate)
        {
            return new AlertSnapshot(
                _activeFaults.OrderBy(f => f, StringComparer.Ordinal).ToList(),
                _disconnected.OrderBy(m => m, StringComparer.Ordinal).ToList(),
                _duplicatesSuppressed,
                _events.Reverse().Take(Math.Clamp(recentEvents, 1, EventCapacity)).ToList(),
                _alertCategories.OrderBy(c => c, StringComparer.Ordinal).ToList(),
                _alertDates.OrderBy(d => d).Select(d => d.ToString("yyyy-MM-dd")).ToList());
        }
    }

    public (int ActiveFaults, int Disconnected, long DuplicatesSuppressed) GetCounts()
    {
        lock (_gate) return (_activeFaults.Count, _disconnected.Count, _duplicatesSuppressed);
    }

    // Must be called inside the lock.
    private AlertEvent AddEvent(string mac, string? sensorType, string type, string detail)
    {
        var evt = new AlertEvent(DateTime.UtcNow, mac, sensorType, type, detail);

        // Only new alerts count, not "cleared" or "reconnected" events.
        if (type == "FaultRaised" || type == "Disconnected")
        {
            _alertCategories.Add(sensorType ?? "Offline");
            _alertDates.Add(DateOnly.FromDateTime(evt.Timestamp));
        }

        _events.Enqueue(evt);
        if (_events.Count > EventCapacity)
            _events.Dequeue();
        return evt;
    }
}

public sealed record AlertEvent(DateTime Timestamp, string DeviceId, string? SensorType, string Type, string Detail);

public sealed record AlertSnapshot(
    List<string> ActiveFaults,
    List<string> DisconnectedNodes,
    long DuplicatesSuppressed,
    List<AlertEvent> RecentEvents,
    List<string> AlertCategories,
    List<string> AlertDates);

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. HashSet<T> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.hashset-1> [Accessed 19 October 2026].
*/
