using SmartX.Api.Models;

// Manual override commands with an undo history. Every command is pushed
// onto a Stack<T>; Undo pops the most recent one and restores the values it
// replaced Last-In-First-Out is exactly the order undo needs, so the stack
// can never revert commands out of order (Microsoft Docs, 2026;
// Sedgewick and Wayne, 2011).

namespace SmartX.Api.Services;

public sealed class CommandService
{
    private readonly Stack<CommandRecord> _undoStack = new();

    // Every command ever issued (including undone ones) for the history list.
    // Queue<T> as a rolling window: the oldest record drops off when full.
    private readonly Queue<CommandRecord> _history = new();
    private const int HistoryCapacity = 100;

    private readonly object _gate = new();
    private long _nextId;

    private readonly DeviceRegistry _registry;
    private readonly SuggestionEngine _engine;

    public CommandService(DeviceRegistry registry, SuggestionEngine engine)
    {
        _registry = registry;
        _engine = engine;
    }

    public CommandResult Execute(CommandRequest request)
    {
        string? actuator = DeviceRegistry.ControllableActuators
            .FirstOrDefault(a => a.Equals(request.Actuator?.Trim(), StringComparison.OrdinalIgnoreCase));

        if (actuator is null)
            return CommandResult.Fail(400, $"Unknown actuator '{request.Actuator}'. Use Valve or Relay.");

        List<string> targets;
        if (request.AllDevices)
        {
            targets = _registry.FindByActuator(actuator);
            if (targets.Count == 0)
                return CommandResult.Fail(404, $"No devices with a {actuator.ToLowerInvariant()} are registered.");
        }
        else
        {
            string mac = MacKey.Normalize(request.DeviceId);
            if (mac.Length == 0)
                return CommandResult.Fail(400, "deviceId is required (or set allDevices to true).");
            if (!_registry.Exists(mac))
                return CommandResult.Fail(404, $"Device {mac} is not known.");
            if (!_registry.Supports(mac, actuator))
                return CommandResult.Fail(400, $"Device {mac} has no {actuator.ToLowerInvariant()} to control.");
            targets = new List<string> { mac };
        }

        CommandRecord record;
        lock (_gate)
        {
            var changes = new List<ActuatorChange>();
            foreach (var mac in targets)
            {
                if (_registry.TrySetOverride(mac, actuator, request.State, out bool? previous))
                    changes.Add(new ActuatorChange(mac, actuator, previous, request.State));
            }

            record = new CommandRecord
            {
                Id = ++_nextId,
                IssuedAt = DateTime.UtcNow,
                Description = Describe(actuator, request.State, request.AllDevices, targets),
                Source = string.IsNullOrWhiteSpace(request.Source) ? "Operator" : request.Source,
                Changes = changes
            };

            _undoStack.Push(record);              // O(1)
            _history.Enqueue(record);
            if (_history.Count > HistoryCapacity)
                _history.Dequeue();
        }

        // Feed the pattern engine outside our lock.
        _engine.RecordCommand(record, request, actuator);
        return CommandResult.Ok(record);
    }

    // Reverts the most recent command. Returns null when there is nothing to undo.
    public CommandRecord? Undo()
    {
        lock (_gate)
        {
            if (!_undoStack.TryPop(out var record))   // O(1)
                return null;

            // Restore in reverse order so that if one command touched the same
            // actuator twice, the oldest value is the one that ends up applied.
            for (int i = record.Changes.Count - 1; i >= 0; i--)
            {
                var change = record.Changes[i];
                _registry.TrySetOverride(change.DeviceId, change.Actuator, change.Previous, out _);
            }

            record.UndoneAt = DateTime.UtcNow;
            return record;
        }
    }

    // Top of the stack first - i.e. the order Undo would revert them.
    public List<CommandRecord> PeekStack(int count)
    {
        lock (_gate) return _undoStack.Take(Math.Clamp(count, 1, 100)).ToList();
    }

    public int UndoDepth
    {
        get { lock (_gate) return _undoStack.Count; }
    }

    // Newest first.
    public List<CommandRecord> GetHistory(int count)
    {
        lock (_gate) return _history.Reverse().Take(Math.Clamp(count, 1, HistoryCapacity)).ToList();
    }

    private static string Describe(string actuator, bool? state, bool all, List<string> targets)
    {
        string verb = (actuator, state) switch
        {
            ("Valve", true) => "Open",
            ("Valve", false) => "Close",
            ("Relay", true) => "Switch on",
            ("Relay", false) => "Switch off",
            _ => "Return to automatic:"
        };

        if (all)
        {
            return actuator == "Valve" && state == false
                ? $"Shut down all valves ({targets.Count} devices)"
                : $"{verb} all {actuator.ToLowerInvariant()}s ({targets.Count} devices)";
        }

        return $"{verb} {actuator.ToLowerInvariant()} on {targets[0]}";
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Stack<T> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.stack-1> [Accessed 19 October 2026].

Sedgewick, R. and Wayne, K., 2011. Algorithms. 4th ed. Boston: Addison-Wesley.
*/
