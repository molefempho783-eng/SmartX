using SmartX.Api.Models;
using SmartX.Api.Services;

// Manual override commands, undo and the insights feed
// (Microsoft Docs, 2026; IIE, 2026).

namespace SmartX.Api.Endpoints;

public static class CommandEndpoints
{
    public static void MapCommandEndpoints(this WebApplication app)
    {
        // Examples:
        //   { "deviceId": "24:6F:28:01:00:03", "actuator": "Valve", "state": true }   open one valve
        //   { "actuator": "Valve", "state": false, "allDevices": true }              shut down all valves
        //   { "deviceId": "24:6F:28:01:00:02", "actuator": "Relay", "state": null }  back to automatic
        app.MapPost("/api/commands", (CommandRequest request, CommandService commands) =>
        {
            var result = commands.Execute(request);
            return result.Success
                ? Results.Ok(new { command = result.Record, undoDepth = commands.UndoDepth })
                : Results.Json(new { error = result.Error }, statusCode: result.StatusCode);
        })
        .WithName("IssueCommand")
        .WithTags("Commands")
        .WithSummary("Issue a manual override (pushed onto the undo stack)");

        app.MapPost("/api/commands/undo", (CommandService commands) =>
        {
            var undone = commands.Undo();
            return undone is null
                ? Results.Conflict(new { error = "Nothing to undo." })
                : Results.Ok(new { undone, undoDepth = commands.UndoDepth });
        })
        .WithName("UndoCommand")
        .WithTags("Commands")
        .WithSummary("Pop the last command off the stack and revert it");

        app.MapGet("/api/commands/stack", (CommandService commands, int? count) =>
            Results.Ok(new { depth = commands.UndoDepth, top = commands.PeekStack(count ?? 10) }))
        .WithName("CommandStack")
        .WithTags("Commands")
        .WithSummary("Commands on the undo stack, top first");

        app.MapGet("/api/commands/history", (CommandService commands, int? count) =>
            Results.Ok(commands.GetHistory(count ?? 50)))
        .WithName("CommandHistory")
        .WithTags("Commands")
        .WithSummary("Every command issued, newest first (undone ones are marked)");

        // Polled by devices (the simulator) so they obey operator overrides.
        app.MapGet("/api/commands/overrides", (DeviceRegistry registry) =>
            Results.Ok(registry.GetAllOverrides()))
        .WithName("ActiveOverrides")
        .WithTags("Commands")
        .WithSummary("Active manual overrides per device");

        // Suggested actions / automated insights for the dashboard.
        app.MapGet("/api/insights", (SuggestionEngine engine, int? max) =>
            Results.Ok(engine.GetInsights(Math.Clamp(max ?? 8, 1, 20))))
        .WithName("Insights")
        .WithTags("Insights")
        .WithSummary("Ranked suggested actions and predictions");

        app.MapGet("/api/insights/patterns", (SuggestionEngine engine) =>
            Results.Ok(engine.GetPatterns()))
        .WithName("LearnedPatterns")
        .WithTags("Insights")
        .WithSummary("The learned trigger -> action table behind the suggestions");
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Minimal APIs quick reference. [online] Available at: <https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis> [Accessed 19 October 2026].
*/
