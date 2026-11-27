using Microsoft.AspNetCore.Mvc;
using SmartX.Api.Services;

// Part 3 endpoint for the historical telemetry log (IIE, 2026).

namespace SmartX.Api.Endpoints;

public static class HistoryEndpoints
{
    public static void MapHistoryEndpoints(this WebApplication app)
    {
        // All readings of one sensor between two times, from the AVL tree.

        app.MapGet("/api/history/range",
            (TelemetryHistory history, string mac, string sensorType,
             [FromQuery(Name = "from")] DateTime? start,
             [FromQuery(Name = "to")] DateTime? end,
             int? limit) =>
            {
                var result = history.RangeQuery(
                    mac,
                    sensorType,
                    start?.ToUniversalTime(),
                    end?.ToUniversalTime(),
                    Math.Clamp(limit ?? 200, 1, 5000));

                return result is null
                    ? Results.NotFound(new { error = $"No {sensorType} history for {mac}." })
                    : Results.Ok(result);
            })
            .WithName("HistoryRange")
            .WithTags("History")
            .WithSummary("Readings of one sensor between two times, from the AVL tree");
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/