using Microsoft.AspNetCore.Mvc;
using SmartX.Api.Services;

// Part 2 read endpoints for the Real-Time Command Stream page
// (Microsoft Docs, 2026; IIE, 2026).

namespace SmartX.Api.Endpoints;

public static class StreamEndpoints
{
    public static void MapStreamEndpoints(this WebApplication app)
    {
        // Live counters: queue depths, bypasses, offline nodes, duplicates.
        app.MapGet("/api/stream/stats", (TelemetryPipeline pipeline, DeviceRegistry registry, AlertTracker alerts) =>
        {
            var (activeFaults, disconnected, duplicates) = alerts.GetCounts();
            int total = registry.Count;

            return Results.Ok(new
            {
                pipeline = pipeline.GetStats(),
                devices = new { total, online = total - disconnected, offline = disconnected },
                alerts = new { activeFaults, disconnected, duplicatesSuppressed = duplicates }
            });
        })
        .WithName("StreamStats")
        .WithTags("Stream")
        .WithSummary("Queue depths, priority bypasses and alert counters");

        // The most recently processed packets, newest first.
        app.MapGet("/api/stream/recent", (TelemetryPipeline pipeline, int? count) =>
            Results.Ok(pipeline.GetRecent(count ?? 50)))
        .WithName("StreamRecent")
        .WithTags("Stream")
        .WithSummary("Recently processed packets (shows which lane each used)");

        // Search / filter devices.
        //   /api/devices?q=zone 2
        //   /api/devices?category=Actuator
        //   /api/devices?alert=critical   (critical | warning | offline | normal | any)
        // Add log=true when the OPERATOR runs the search (not on background
        // refreshes) so the suggestion engine learns from it.
        app.MapGet("/api/devices", (DeviceRegistry registry, AlertTracker alerts, SuggestionEngine engine,
                                    string? q, string? category, string? alert, bool? log) =>
        {
            if (log == true) engine.RecordSearch(q);
            return Results.Ok(registry.Search(q, category, alert, alerts.GetDisconnected()));
        })
        .WithName("SearchDevices")
        .WithTags("Devices")
        .WithSummary("Search live devices by text, category or alert state");

        // O(1) lookup of one device by MAC.
        // log=true when the operator opens the device (teaches the engine).
        app.MapGet("/api/devices/{mac}", (string mac, DeviceRegistry registry, AlertTracker alerts,
                                          SuggestionEngine engine, bool? log) =>
        {
            if (log == true && registry.Exists(mac)) engine.RecordView(mac);
            var device = registry.Find(mac, alerts.IsDisconnected(mac));
            return device is null
                ? Results.NotFound(new { error = $"Device {mac} is not known." })
                : Results.Ok(device);
        })
        .WithName("GetDevice")
        .WithTags("Devices")
        .WithSummary("Get one device's live state by MAC address");

        // Time-ordered history from the SortedDictionary.
        //   /api/devices/{mac}/history?sensorType=Moisture&max=120
        //   /api/devices/{mac}/history?from=2026-10-19T12:00:00Z&to=2026-10-19T12:05:00Z
        app.MapGet("/api/devices/{mac}/history",
            (string mac, TelemetryHistory history, string? sensorType,
             [FromQuery(Name = "from")] DateTime? start,
             [FromQuery(Name = "to")] DateTime? end,
             int? max) =>
            {
                // Query-string dates may arrive as local time; history is stored in UTC.
                DateTime? fromUtc = start?.ToUniversalTime();
                DateTime? toUtc = end?.ToUniversalTime();
                return Results.Ok(history.Query(mac, sensorType, fromUtc, toUtc, max));
            })
        .WithName("DeviceHistory")
        .WithTags("Devices")
        .WithSummary("Timestamp-ordered history for a device");

        // Active faults, disconnected nodes and the recent alert log.
        app.MapGet("/api/alerts", (AlertTracker alerts, int? count) =>
            Results.Ok(alerts.GetSnapshot(count ?? 50)))
        .WithName("Alerts")
        .WithTags("Alerts")
        .WithSummary("Unique active faults, disconnected nodes and alert events");
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Minimal APIs quick reference. [online] Available at: <https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis> [Accessed 19 October 2026].
*/
