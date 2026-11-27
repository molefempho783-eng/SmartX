// Client-side mirrors of the Part 2 API responses, plus display helpers for
// the Command Stream page (IIE, 2026).
//
// Enums arrive from the API as text ("Critical", "Priority"), so they are
// plain strings here.

namespace SmartX.Maui.Models;

// GET /api/stream/stats
public class StreamStats
{
    public PipelineStats Pipeline { get; set; } = new();
    public DeviceCounts Devices { get; set; } = new();
    public AlertCounts Alerts { get; set; } = new();
}

public class PipelineStats
{
    public int StandardDepth { get; set; }
    public int PriorityDepth { get; set; }
    public long StandardEnqueued { get; set; }
    public long PriorityEnqueued { get; set; }
    public long Processed { get; set; }
    public long CriticalBypasses { get; set; }
    public long Rejected { get; set; }
    public int PeakStandardDepth { get; set; }
    public double AvgStandardWaitMs { get; set; }
    public double AvgPriorityWaitMs { get; set; }
}

public class DeviceCounts
{
    public int Total { get; set; }
    public int Online { get; set; }
    public int Offline { get; set; }
}

public class AlertCounts
{
    public int ActiveFaults { get; set; }
    public int Disconnected { get; set; }
    public long DuplicatesSuppressed { get; set; }
}

// GET /api/devices and /api/devices/{mac}
public class DeviceSnapshot
{
    public string Mac { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public bool IsRegistered { get; set; }
    public bool IsOnline { get; set; }
    public DateTime? LastSeen { get; set; }
    public long PacketCount { get; set; }
    public string Severity { get; set; } = "Normal";
    public string? AlertReason { get; set; }
    public Dictionary<string, double> LatestReadings { get; set; } = new();
    public Dictionary<string, bool> Actuators { get; set; } = new();
    public Dictionary<string, bool> Overrides { get; set; } = new();
}

// GET /api/devices/{mac}/history
public class HistoryPoint
{
    public DateTime Timestamp { get; set; }
    public double Value { get; set; }
}

// GET /api/stream/recent
public class ProcessedPacket
{
    public long Sequence { get; set; }
    public string DeviceId { get; set; } = string.Empty;
    public string SensorType { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string Severity { get; set; } = "Normal";
    public string? AlertReason { get; set; }
    public string Lane { get; set; } = "Standard";
    public int JumpedAhead { get; set; }
    public double WaitMs { get; set; }
    public DateTime Timestamp { get; set; }
    public DateTime ProcessedAt { get; set; }

    public bool IsPriority => Lane == "Priority";
    public string TimeText => ProcessedAt.ToLocalTime().ToString("HH:mm:ss");
    public string LaneText => IsPriority ? "PRIORITY" : "STANDARD";
    public string ReadingText => $"{SensorType}={Value}{Unit}";
    public string DetailText => IsPriority
        ? (JumpedAhead > 0 ? $"jumped ahead of {JumpedAhead} queued" : $"waited {WaitMs:0} ms")
        : $"waited {WaitMs:0} ms";

    public Color LaneColor => IsPriority ? Color.FromArgb("#fca5a5") : Color.FromArgb("#93c5fd");
    public Color RowBackground => IsPriority ? Color.FromArgb("#2e1a1a") : Color.FromArgb("#1a1e2e");
    public Color TextColor => Severity switch
    {
        "Critical" => Color.FromArgb("#fca5a5"),
        "Warning" => Color.FromArgb("#fde68a"),
        _ => Color.FromArgb("#d1d5db")
    };
}

// GET /api/alerts
public class AlertSnapshot
{
    public List<string> ActiveFaults { get; set; } = new();
    public List<string> DisconnectedNodes { get; set; } = new();
    public long DuplicatesSuppressed { get; set; }
    public List<AlertEvent> RecentEvents { get; set; } = new();
}

public class AlertEvent
{
    public DateTime Timestamp { get; set; }
    public string DeviceId { get; set; } = string.Empty;
    public string? SensorType { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;

    public string TimeText => Timestamp.ToLocalTime().ToString("HH:mm:ss");
    public string TypeText => Type switch
    {
        "FaultRaised" => "FAULT",
        "FaultCleared" => "CLEARED",
        "Disconnected" => "OFFLINE",
        "Reconnected" => "BACK ONLINE",
        _ => Type.ToUpperInvariant()
    };
    public Color TypeColor => Type switch
    {
        "FaultRaised" => Color.FromArgb("#991b1b"),
        "Disconnected" => Color.FromArgb("#9a3412"),
        _ => Color.FromArgb("#2e7d32")
    };
    public Color TypeBackground => Type switch
    {
        "FaultRaised" => Color.FromArgb("#F8CECC"),
        "Disconnected" => Color.FromArgb("#FFE6CC"),
        _ => Color.FromArgb("#D5E8D4")
    };
}

// POST /api/commands
public class CommandRequest
{
    public string? DeviceId { get; set; }
    public string Actuator { get; set; } = "Valve";
    public bool? State { get; set; }
    public bool AllDevices { get; set; }
    public string Source { get; set; } = "Operator";
}

public class ActuatorChange
{
    public string DeviceId { get; set; } = string.Empty;
    public string Actuator { get; set; } = string.Empty;
    public bool? Previous { get; set; }
    public bool? Applied { get; set; }
}

public class CommandRecord
{
    public long Id { get; set; }
    public DateTime IssuedAt { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Source { get; set; } = "Operator";
    public List<ActuatorChange> Changes { get; set; } = new();
    public DateTime? UndoneAt { get; set; }

    public string TimeText => IssuedAt.ToLocalTime().ToString("HH:mm:ss");
    public string SourceText => Source == "Suggestion" ? "from insight" : "manual";
}

// GET /api/commands/stack
public class CommandStack
{
    public int Depth { get; set; }
    public List<CommandRecord> Top { get; set; } = new();
}

// GET /api/insights
public class Insight
{
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public double Score { get; set; }
    public double? Confidence { get; set; }
    public string? DeviceId { get; set; }
    public CommandRequest? SuggestedCommand { get; set; }
    public string? SuggestedSearch { get; set; }

    public string KindText => Kind.ToUpperInvariant();
    public string ConfidenceText => Confidence is double c ? $"{c:P0} confidence" : string.Empty;
    public bool HasConfidence => Confidence.HasValue;

    public bool HasAction => SuggestedCommand is not null || !string.IsNullOrEmpty(SuggestedSearch) || !string.IsNullOrEmpty(DeviceId);
    public string ActionText => SuggestedCommand is not null ? "Apply"
        : !string.IsNullOrEmpty(SuggestedSearch) ? "Search"
        : "Inspect";

    public Color KindColor => Kind switch
    {
        "Learned" => Color.FromArgb("#5b21b6"),
        "Predicted" => Color.FromArgb("#9a3412"),
        "Watchlist" => Color.FromArgb("#1F4E79"),
        _ => Color.FromArgb("#2e7d32")
    };
    public Color KindBackground => Kind switch
    {
        "Learned" => Color.FromArgb("#EDE9FE"),
        "Predicted" => Color.FromArgb("#FFE6CC"),
        "Watchlist" => Color.FromArgb("#DAE8FC"),
        _ => Color.FromArgb("#D5E8D4")
    };
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
