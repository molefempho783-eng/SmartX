// "Suggested Actions / Automated Insights" shown on the Command Stream page
// (IIE, 2026).

namespace SmartX.Api.Models;

// Kind is one of:
//   Learned     - mined from what the operator did after the same alert before
//   Recommended - rule-based default when nothing has been learned yet
//   Predicted   - trend analysis says a reading is about to cross a threshold
//   Watchlist   - a frequently searched device group currently has problems
public sealed record Insight(
    string Id,
    string Kind,
    string Title,
    string Detail,
    double Score,
    double? Confidence,
    string? DeviceId,
    CommandRequest? SuggestedCommand,
    string? SuggestedSearch);

// An operator action the engine has seen, stored once so it can be replayed
// as a suggestion.
public sealed record LearnedAction(
    string Key,
    string Label,
    CommandRequest? Command,
    string? DeviceId,
    string? Search);

// Read-only view of the learned pattern table (for the README / demo).
public sealed record LearnedPattern(
    string Trigger,
    int TriggerCount,
    List<LearnedFollowUp> FollowUps);

public sealed record LearnedFollowUp(string Action, int Count, double Confidence);

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
