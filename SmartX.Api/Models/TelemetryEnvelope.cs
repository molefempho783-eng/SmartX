using System.Globalization;

//a single, non-generic shape that every TelemetryPacket<T> is
// converted into once it hits the API, so the queues can hold float, int and
// bool readings side by side (IIE, 2026).

namespace SmartX.Api.Models;

public enum AlertSeverity
{
    Normal = 0,
    Warning = 1,
    Critical = 2
}

// Which queue a packet travelled through (IIE, 2026).
public enum QueueLane
{
    Standard,
    Priority
}

public sealed class TelemetryEnvelope
{
    // Arrival order, assigned by the pipeline. Used as a tie-breaker so the
    // priority queue stays first-come-first-served for equally urgent alerts
    // (Sedgewick and Wayne, 2011).
    public long Sequence { get; set; }

    public string DeviceId { get; init; } = string.Empty;
    public string SensorType { get; init; } = string.Empty;

    // Numeric copy of the reading (bool -> 1/0) so thresholds and history
    // can work on one type (IIE, 2026).
    public double NumericValue { get; init; }

    // The reading exactly as the device sent it, formatted with the
    // invariant culture so "55.5" never becomes "55,5" on en-ZA machines
    // (Microsoft Docs, 2026a).
    public string RawValue { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    // Time the device took the reading.
    public DateTime Timestamp { get; init; }

    // Time the API put the packet in a queue - used to measure wait time.
    public DateTime EnqueuedAt { get; set; }

    public AlertSeverity Severity { get; set; }
    public string? AlertReason { get; set; }

    // How urgent a critical packet is (distance past its threshold).
    // Higher = processed sooner inside the priority queue.
    public double Urgency { get; set; }

    public QueueLane Lane { get; set; }

    // How many standard packets were still waiting when this packet was
    // taken from the priority queue - i.e. how many it jumped ahead of.
    public int JumpedAhead { get; set; }

    // Wraps a generic packet. T stays strongly typed up to this point; the
    // caller supplies the numeric and text forms so no boxing is needed
    // (Albahari and Albahari, 2022).
    public static TelemetryEnvelope From<T>(TelemetryPacket<T> packet, double numericValue, string rawValue) => new()
    {
        DeviceId = MacKey.Normalize(packet.DeviceId),
        SensorType = (packet.SensorType ?? string.Empty).Trim(),
        NumericValue = numericValue,
        RawValue = rawValue,
        Unit = packet.Unit ?? string.Empty,
        Timestamp = packet.Timestamp == default ? DateTime.UtcNow : packet.Timestamp
    };

    // Same format as Part 1 so the existing telemetry dashboard can still
    // parse the log: "[HH:mm:ss] DeviceId SensorType=Value Unit" (IIE, 2026).
    public string ToLogLine()
        => string.Format(CultureInfo.InvariantCulture,
                         "[{0:HH:mm:ss}] {1} {2}={3} {4}",
                         Timestamp, DeviceId, SensorType, RawValue, Unit).TrimEnd();
}

// A packet after the background processor has handled it - what the
// Command Stream page will display (IIE, 2026).
public sealed record ProcessedPacket(
    long Sequence,
    string DeviceId,
    string SensorType,
    string Value,
    string Unit,
    AlertSeverity Severity,
    string? AlertReason,
    QueueLane Lane,
    int JumpedAhead,
    double WaitMs,
    DateTime Timestamp,
    DateTime ProcessedAt);

// Device identifiers are used as dictionary keys, so every MAC is put into
// one canonical form first. "24-6f-28-01-00-01" and "24:6F:28:01:00:01" must
// map to the same key or the dictionary would treat them as two devices
// (IEEE, 2016; Microsoft Docs, 2026b).
public static class MacKey
{
    public static string Normalize(string? id)
        => (id ?? string.Empty).Trim().ToUpperInvariant().Replace('-', ':');
}

/* Reference List
Albahari, J. and Albahari, B., 2022. C# 10 in a nutshell: The definitive reference. Sebastopol: O'Reilly Media.

IEEE, 2016. Guidelines for use of extended unique identifier (EUI), organizationally unique identifier (OUI), and company ID (CID). New York: IEEE Standards Association.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026a. CultureInfo.InvariantCulture property. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.globalization.cultureinfo.invariantculture> [Accessed 19 October 2026].

Microsoft Docs, 2026b. Dictionary<TKey,TValue> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.dictionary-2> [Accessed 19 October 2026].

Sedgewick, R. and Wayne, K., 2011. Algorithms. 4th ed. Boston: Addison-Wesley.
*/
