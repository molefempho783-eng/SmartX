// Live state of one device, held in the DeviceRegistry dictionary (IIE, 2026).

namespace SmartX.Api.Models;

public sealed class DeviceState
{
    public string Mac { get; init; } = string.Empty;
    public string Location { get; set; } = "Unassigned";
    public string Category { get; set; } = "Unregistered";

    // False when telemetry arrives from a MAC nobody registered - the device
    // is still tracked, but flagged so an operator can register it.
    public bool IsRegistered { get; set; }

    public DateTime? LastSeen { get; set; }
    public bool IsOnline { get; set; }
    public long PacketCount { get; set; }

    // Latest value per sensor type, e.g. "Moisture" -> 42.1 (Microsoft Docs, 2026).
    public Dictionary<string, double> LatestReadings { get; } = new(StringComparer.OrdinalIgnoreCase);

    // Latest severity per sensor type, so a device with a normal moisture
    // reading but a critical power reading still shows as critical.
    public Dictionary<string, AlertSeverity> SensorSeverity { get; } = new(StringComparer.OrdinalIgnoreCase);

    // On/off state of actuators such as "Valve", "Pump" or "Relay".
    public Dictionary<string, bool> Actuators { get; } = new(StringComparer.OrdinalIgnoreCase);

    // Manual overrides set by operator commands, e.g. "Valve" -> false.
    // A missing key means the actuator runs on automatic control. The device
    // reads these and obeys them (IIE, 2026).
    public Dictionary<string, bool> Overrides { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? LastAlertReason { get; set; }

    public AlertSeverity CurrentSeverity
        => SensorSeverity.Count == 0 ? AlertSeverity.Normal : SensorSeverity.Values.Max();

    // Copies the mutable state into an immutable record so the API can
    // serialise it while the processor keeps writing to the original
    // (Albahari and Albahari, 2022).
    public DeviceSnapshot ToSnapshot(bool isDisconnected) => new(
        Mac,
        Location,
        Category,
        IsRegistered,
        IsOnline && !isDisconnected,
        LastSeen,
        PacketCount,
        CurrentSeverity,
        isDisconnected ? "Disconnected" : LastAlertReason,
        new Dictionary<string, double>(LatestReadings, StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, bool>(Actuators, StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, bool>(Overrides, StringComparer.OrdinalIgnoreCase));
}

public sealed record DeviceSnapshot(
    string Mac,
    string Location,
    string Category,
    bool IsRegistered,
    bool IsOnline,
    DateTime? LastSeen,
    long PacketCount,
    AlertSeverity Severity,
    string? AlertReason,
    Dictionary<string, double> LatestReadings,
    Dictionary<string, bool> Actuators,
    Dictionary<string, bool> Overrides);

/* Reference List
Albahari, J. and Albahari, B., 2022. C# 10 in a nutshell: The definitive reference. Sebastopol: O'Reilly Media.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Dictionary<TKey,TValue> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.dictionary-2> [Accessed 19 October 2026].
*/
