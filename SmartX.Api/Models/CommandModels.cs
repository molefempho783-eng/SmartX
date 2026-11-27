// Manual override commands and the records kept on the undo stack
// (IIE, 2026).

namespace SmartX.Api.Models;

public sealed class CommandRequest
{
    // Target device. Ignored when AllDevices is true.
    public string? DeviceId { get; set; }

    // "Valve" (irrigation valves) or "Relay" (smart relays on power meters).
    public string Actuator { get; set; } = "Valve";

    // true = open / on, false = closed / off,
    // null = release the override and return to automatic control.
    public bool? State { get; set; }

    // Apply to every device that has this actuator, e.g. "shut down all valves".
    public bool AllDevices { get; set; }

    // "Operator" for a button press, "Suggestion" when applied from an insight.
    public string Source { get; set; } = "Operator";
}

// One actuator that a command changed, with the value it had before so the
// change can be reversed. null means "automatic" (no override).
public sealed record ActuatorChange(string DeviceId, string Actuator, bool? Previous, bool? Applied);

public sealed class CommandRecord
{
    public long Id { get; init; }
    public DateTime IssuedAt { get; init; }
    public string Description { get; init; } = string.Empty;
    public string Source { get; init; } = "Operator";
    public List<ActuatorChange> Changes { get; init; } = new();

    // Set when the command is reverted with Undo.
    public DateTime? UndoneAt { get; set; }
}

public sealed record CommandResult(bool Success, int StatusCode, string? Error, CommandRecord? Record)
{
    public static CommandResult Ok(CommandRecord record) => new(true, 200, null, record);
    public static CommandResult Fail(int statusCode, string error) => new(false, statusCode, error, null);
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
