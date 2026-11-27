using SmartX.Api.Models;

// Live device registry. A Dictionary<TKey,TValue> keyed by the normalised
// MAC address gives O(1) average lookup when a packet arrives, instead of
// searching a list of thousands of devices (Microsoft Docs, 2026;
// Sedgewick and Wayne, 2011).

namespace SmartX.Api.Services;

public sealed class DeviceRegistry
{
    // Ordinal comparer: MACs are already upper-cased by MacKey.Normalize, so
    // a plain ordinal hash is the fastest correct choice (Microsoft Docs, 2026).
    private readonly Dictionary<string, DeviceState> _devices = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    // Sensor types that report an on/off actuator state.
    private static readonly HashSet<string> ActuatorTypes =
        new(StringComparer.OrdinalIgnoreCase) { "Valve", "Pump", "Relay" };

    public void Register(SensorRegistration reg)
    {
        string key = MacKey.Normalize(reg.MacAddress);

        lock (_gate)
        {
            if (!_devices.TryGetValue(key, out var device))
            {
                device = new DeviceState { Mac = key };
                _devices.Add(key, device);
            }

            device.Location = reg.Location;
            device.Category = reg.Category;
            device.IsRegistered = true;
        }
    }

    // Updates a device from a processed packet. Unknown devices are added
    // automatically (flagged as unregistered) so no telemetry is lost.
    // Returns true if the device had gone silent and has now come back.
    public bool RecordPacket(TelemetryEnvelope env)
    {
        lock (_gate)
        {
            // Single O(1) lookup (Microsoft Docs, 2026).
            if (!_devices.TryGetValue(env.DeviceId, out var device))
            {
                device = new DeviceState { Mac = env.DeviceId };
                _devices.Add(env.DeviceId, device);
            }

            bool cameBack = device.LastSeen.HasValue && !device.IsOnline;

            device.LastSeen = DateTime.UtcNow;
            device.IsOnline = true;
            device.PacketCount++;
            device.LatestReadings[env.SensorType] = env.NumericValue;
            device.SensorSeverity[env.SensorType] = env.Severity;

            if (env.Severity != AlertSeverity.Normal)
                device.LastAlertReason = env.AlertReason;
            else if (device.CurrentSeverity == AlertSeverity.Normal)
                device.LastAlertReason = null;

            if (ActuatorTypes.Contains(env.SensorType))
                device.Actuators[env.SensorType] = env.NumericValue != 0;

            return cameBack;
        }
    }

    public DeviceSnapshot? Find(string mac, bool isDisconnected)
    {
        lock (_gate)
        {
            return _devices.TryGetValue(MacKey.Normalize(mac), out var d)
                ? d.ToSnapshot(isDisconnected)
                : null;
        }
    }

    // Returns every device that has not reported within the timeout and
    // marks it offline. Note this returns ALL stale devices on every call,
    // not only new ones - the AlertTracker's HashSet is what stops the same
    // device being alerted twice (IIE, 2026).
    public List<string> MarkStaleDevices(TimeSpan timeout)
    {
        var cutoff = DateTime.UtcNow - timeout;
        var stale = new List<string>();

        lock (_gate)
        {
            foreach (var device in _devices.Values)
            {
                if (device.LastSeen.HasValue && device.LastSeen.Value < cutoff)
                {
                    device.IsOnline = false;
                    stale.Add(device.Mac);
                }
            }
        }

        return stale;
    }

    // Search / filter used by the Command Stream page.
    //   query    : matches MAC, location, category or a sensor type
    //   category : exact category, e.g. "Actuator"
    //   alert    : "critical", "warning", "offline", "normal" or "any"
    public List<DeviceSnapshot> Search(string? query, string? category, string? alert, IReadOnlySet<string> disconnected)
    {
        lock (_gate)
        {
            IEnumerable<DeviceState> results = _devices.Values;

            if (!string.IsNullOrWhiteSpace(category))
                results = results.Where(d => d.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(query))
            {
                string q = query.Trim();
                results = results.Where(d =>
                    d.Mac.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    d.Location.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    d.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    d.LatestReadings.Keys.Any(k => k.Contains(q, StringComparison.OrdinalIgnoreCase)));
            }

            if (!string.IsNullOrWhiteSpace(alert))
            {
                results = alert.Trim().ToLowerInvariant() switch
                {
                    "critical" => results.Where(d => d.CurrentSeverity == AlertSeverity.Critical),
                    "warning" => results.Where(d => d.CurrentSeverity == AlertSeverity.Warning),
                    "offline" => results.Where(d => disconnected.Contains(d.Mac)),
                    "normal" => results.Where(d => d.CurrentSeverity == AlertSeverity.Normal && !disconnected.Contains(d.Mac)),
                    "any" => results.Where(d => d.CurrentSeverity != AlertSeverity.Normal || disconnected.Contains(d.Mac)),
                    _ => results
                };
            }

            return results
                .Select(d => d.ToSnapshot(disconnected.Contains(d.Mac)))
                .OrderByDescending(d => d.AlertReason == "Disconnected")
                .ThenByDescending(d => d.Severity)
                .ThenBy(d => d.Mac, StringComparer.Ordinal)
                .ToList();
        }
    }

    public int Count { get { lock (_gate) return _devices.Count; } }

    public List<DeviceSnapshot> All(IReadOnlySet<string> disconnected) => Search(null, null, null, disconnected);

    // ------------------------------------------------------------ commands

    // Actuators an operator can override.
    public static readonly string[] ControllableActuators = { "Valve", "Relay" };

    public bool Exists(string mac)
    {
        lock (_gate) return _devices.ContainsKey(MacKey.Normalize(mac));
    }

    // Valves live on Actuator devices, relays on Power Consumption meters.
    // A device that has reported the actuator in telemetry also counts.
    private static bool Supports(DeviceState d, string actuator) =>
        d.Actuators.ContainsKey(actuator) ||
        (actuator.Equals("Valve", StringComparison.OrdinalIgnoreCase) &&
            d.Category.Equals("Actuator", StringComparison.OrdinalIgnoreCase)) ||
        (actuator.Equals("Relay", StringComparison.OrdinalIgnoreCase) &&
            d.Category.Equals("Power Consumption", StringComparison.OrdinalIgnoreCase));

    public bool Supports(string mac, string actuator)
    {
        lock (_gate)
            return _devices.TryGetValue(MacKey.Normalize(mac), out var d) && Supports(d, actuator);
    }

    public List<string> FindByActuator(string actuator)
    {
        lock (_gate)
            return _devices.Values.Where(d => Supports(d, actuator)).Select(d => d.Mac).OrderBy(m => m, StringComparer.Ordinal).ToList();
    }

    // Sets (or clears, when state is null) an override and reports the
    // previous value so the command can be undone.
    public bool TrySetOverride(string mac, string actuator, bool? state, out bool? previous)
    {
        lock (_gate)
        {
            if (!_devices.TryGetValue(MacKey.Normalize(mac), out var d))
            {
                previous = null;
                return false;
            }

            previous = d.Overrides.TryGetValue(actuator, out bool old) ? old : null;

            if (state is null)
                d.Overrides.Remove(actuator);
            else
                d.Overrides[actuator] = state.Value;

            return true;
        }
    }

    // Every active override, polled by devices (the simulator) so they can
    // obey operator commands.
    public Dictionary<string, Dictionary<string, bool>> GetAllOverrides()
    {
        lock (_gate)
        {
            return _devices.Values
                .Where(d => d.Overrides.Count > 0)
                .ToDictionary(d => d.Mac,
                              d => new Dictionary<string, bool>(d.Overrides, StringComparer.OrdinalIgnoreCase),
                              StringComparer.Ordinal);
        }
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Dictionary<TKey,TValue> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.dictionary-2> [Accessed 19 October 2026].

Sedgewick, R. and Wayne, K., 2011. Algorithms. 4th ed. Boston: Addison-Wesley.
*/
