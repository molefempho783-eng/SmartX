// Centralised API client for the MAUI frontend (Microsoft Docs, 2026).

using System.Net.Http.Json;
using SmartX.Maui.Models;

namespace SmartX.Maui.Services;

public class ApiService
{
    private readonly HttpClient _http;

    // Single source of truth for the backend port. Must match the
    // applicationUrl in SmartX.Api/Properties/launchSettings.json and the
    // host port published by docker-compose.yml (IIE, 2026).
    public const int ApiPort = 5000;

    public ApiService()
    {
        // Platform-aware base URL (Microsoft Docs, 2026):
        // - Windows desktop:    http://localhost:5000
        // - Android emulator:   http://10.0.2.2:5000 (host loopback alias)
        // - iOS simulator:      http://localhost:5000
        // - Mac Catalyst:       http://localhost:5000
        var host = DeviceInfo.Platform == DevicePlatform.Android
            ? "10.0.2.2"
            : "localhost";

        _http = new HttpClient
        {
            BaseAddress = new Uri($"http://{host}:{ApiPort}"),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public string BaseAddress => _http.BaseAddress?.ToString() ?? "(not set)";

    // Set on every dashboard poll so the UI can show connection state without
    // issuing a second request (Microsoft Docs, 2026).
    public bool IsApiOnline { get; private set; }

    // GET /api/sensors (IIE, 2026).
    public async Task<List<SensorRegistration>> GetSensorsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<List<SensorRegistration>>("api/sensors")
                   ?? new List<SensorRegistration>();
        }
        catch
        {
            return new List<SensorRegistration>();
        }
    }

    // POST /api/sensors/register (IIE, 2026).
    public async Task<bool> RegisterSensorAsync(SensorRegistration reg)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("api/sensors/register", reg);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    // POST /api/sensors/{mac}/attachment - multipart form upload
    // (Microsoft Docs, 2026).
    public async Task<bool> UploadAttachmentAsync(string mac, FileResult file)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            using var stream = await file.OpenReadAsync();
            var fileContent = new StreamContent(stream);
            fileContent.Headers.ContentType =
                new System.Net.Http.Headers.MediaTypeHeaderValue(
                    string.IsNullOrWhiteSpace(file.ContentType)
                        ? "application/octet-stream"
                        : file.ContentType);
            content.Add(fileContent, "file", file.FileName);

            var response = await _http.PostAsync(
                $"api/sensors/{Uri.EscapeDataString(mac)}/attachment", content);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    // Generic helper: one method posts TelemetryPacket<float>, <int> or <bool>
    // without boxing, because T is resolved at compile time
    // (Albahari and Albahari, 2022).
    private async Task<bool> PostPacketAsync<T>(string route, TelemetryPacket<T> packet)
    {
        try
        {
            var response = await _http.PostAsJsonAsync(route, packet);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public Task<bool> SendMoistureAsync(string deviceId, float value) =>
        PostPacketAsync("api/telemetry/moisture", new TelemetryPacket<float>
        {
            DeviceId = deviceId,
            SensorType = "Moisture",
            Value = value,
            Unit = "%"
        });

    public Task<bool> SendWattageAsync(string deviceId, int value) =>
        PostPacketAsync("api/telemetry/power", new TelemetryPacket<int>
        {
            DeviceId = deviceId,
            SensorType = "Wattage",
            Value = value,
            Unit = "W"
        });

    public Task<bool> SendValveAsync(string deviceId, bool isOpen) =>
        PostPacketAsync("api/telemetry/valve", new TelemetryPacket<bool>
        {
            DeviceId = deviceId,
            SensorType = "Valve",
            Value = isOpen,
            Unit = ""
        });

    // POST /api/telemetry/batch (IIE, 2026).
    public async Task<string> StoreBatchAsync(int batchIndex, float[] moisture, int[] wattage)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("api/telemetry/batch", new
            {
                batchIndex,
                moistureValues = moisture,
                wattageValues = wattage
            });
            return response.IsSuccessStatusCode
                ? await response.Content.ReadAsStringAsync()
                : $"Batch store failed ({(int)response.StatusCode}).";
        }
        catch (Exception ex)
        {
            return $"Batch store failed: {ex.Message}";
        }
    }

    // GET /api/telemetry/batches/summary (IIE, 2026).
    public async Task<string> GetBatchSummaryAsync()
    {
        try
        {
            return await _http.GetStringAsync("api/telemetry/batches/summary");
        }
        catch (Exception ex)
        {
            return $"Batch summary failed: {ex.Message}";
        }
    }

    // POST /api/deployment/validate - sends a nested Facility > Zone > Sub-Zone
    // tree for recursive validation (IIE, 2026).
    public async Task<string> ValidateDeploymentAsync(object tree)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("api/deployment/validate", tree);
            return await response.Content.ReadAsStringAsync();
        }
        catch (Exception ex)
        {
            return $"Validation failed: {ex.Message}";
        }
    }

    // GET /api/demo/operator-overloading (IIE, 2026).
    public async Task<string> GetOperatorDemoAsync()
    {
        try
        {
            return await _http.GetStringAsync("api/demo/operator-overloading");
        }
        catch (Exception ex)
        {
            return $"Demo failed: {ex.Message}";
        }
    }

    // GET /api/dashboard/summary (IIE, 2026).
    public async Task<DashboardSummary> GetDashboardSummaryAsync()
    {
        try
        {
            var summary = await _http.GetFromJsonAsync<DashboardSummary>("api/dashboard/summary")
                          ?? new DashboardSummary();
            IsApiOnline = true;
            return summary;
        }
        catch
        {
            IsApiOnline = false;
            return new DashboardSummary();
        }
    }

    // ================================================================
    // PART 2 - REAL-TIME COMMAND STREAM (IIE, 2026)
    // Each call returns null when the API cannot be reached, so the page
    // can show an offline state instead of crashing (Microsoft Docs, 2026).
    // ================================================================

    private async Task<T?> GetOrNullAsync<T>(string route) where T : class
    {
        try
        {
            var result = await _http.GetFromJsonAsync<T>(route);
            IsApiOnline = true;
            return result;
        }
        catch
        {
            IsApiOnline = false;
            return null;
        }
    }

    private static string Query(params (string Key, string? Value)[] parts)
    {
        var pairs = parts
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value!)}");
        string joined = string.Join("&", pairs);
        return joined.Length == 0 ? string.Empty : "?" + joined;
    }

    // GET /api/stream/stats
    public Task<StreamStats?> GetStreamStatsAsync() =>
        GetOrNullAsync<StreamStats>("api/stream/stats");

    // GET /api/stream/recent
    public Task<List<ProcessedPacket>?> GetRecentPacketsAsync(int count) =>
        GetOrNullAsync<List<ProcessedPacket>>($"api/stream/recent?count={count}");

    // GET /api/devices - search / filter. log=true only when the operator
    // runs the search, so the suggestion engine learns from it.
    public Task<List<DeviceSnapshot>?> SearchDevicesAsync(string? query, string? category, string? alert, bool log) =>
        GetOrNullAsync<List<DeviceSnapshot>>("api/devices" + Query(
            ("q", query), ("category", category), ("alert", alert), ("log", log ? "true" : null)));

    // GET /api/devices/{mac}
    public Task<DeviceSnapshot?> GetDeviceAsync(string mac, bool log) =>
        GetOrNullAsync<DeviceSnapshot>($"api/devices/{Uri.EscapeDataString(mac)}" + (log ? "?log=true" : string.Empty));

    // GET /api/devices/{mac}/history
    public Task<Dictionary<string, List<HistoryPoint>>?> GetHistoryAsync(string mac, int max) =>
        GetOrNullAsync<Dictionary<string, List<HistoryPoint>>>($"api/devices/{Uri.EscapeDataString(mac)}/history?max={max}");

    // GET /api/alerts
    public Task<AlertSnapshot?> GetAlertsAsync(int count) =>
        GetOrNullAsync<AlertSnapshot>($"api/alerts?count={count}");

    // GET /api/insights
    public Task<List<Insight>?> GetInsightsAsync(int max) =>
        GetOrNullAsync<List<Insight>>($"api/insights?max={max}");

    // GET /api/commands/stack
    public Task<CommandStack?> GetCommandStackAsync(int count) =>
        GetOrNullAsync<CommandStack>($"api/commands/stack?count={count}");

    // POST /api/commands
    public async Task<(bool Ok, string Message)> SendCommandAsync(CommandRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("api/commands", request);
            var body = await response.Content.ReadFromJsonAsync<CommandResponse>();
            return response.IsSuccessStatusCode
                ? (true, $"Sent: {body?.Command?.Description}")
                : (false, body?.Error ?? $"Command failed ({(int)response.StatusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Command failed: {ex.Message}");
        }
    }

    // POST /api/commands/undo
    public async Task<(bool Ok, string Message)> UndoAsync()
    {
        try
        {
            var response = await _http.PostAsync("api/commands/undo", null);
            var body = await response.Content.ReadFromJsonAsync<CommandResponse>();
            return response.IsSuccessStatusCode
                ? (true, $"Undone: {body?.Undone?.Description}")
                : (false, body?.Error ?? "Nothing to undo.");
        }
        catch (Exception ex)
        {
            return (false, $"Undo failed: {ex.Message}");
        }
    }
    // PART 3 - NETWORK TOPOLOGY AND MESH ROUTING (IIE, 2026)

    // GET /api/topology
    public Task<TopologySnapshot?> GetTopologyAsync() =>
        GetOrNullAsync<TopologySnapshot>("api/topology");

    // GET /api/topology/route/{id}
    public Task<RouteInfo?> GetRouteAsync(string mac) =>
        GetOrNullAsync<RouteInfo>($"api/topology/route/{Uri.EscapeDataString(mac)}");

    // GET /api/topology/traversal?mode=bfs|dfs
    public Task<TraversalInfo?> GetTraversalAsync(string mode) =>
        GetOrNullAsync<TraversalInfo>($"api/topology/traversal?mode={mode}");

    // GET /api/topology/mst?algorithm=prim|kruskal
    public Task<MstInfo?> GetMstAsync(string algorithm) =>
        GetOrNullAsync<MstInfo>($"api/topology/mst?algorithm={algorithm}");

    // GET /api/history/range (AVL tree range query)
    public Task<HistoryRangeResult?> GetHistoryRangeAsync(string mac, string sensorType, DateTime? from, DateTime? to) =>
        GetOrNullAsync<HistoryRangeResult>("api/history/range" + Query(
            ("mac", mac),
            ("sensorType", sensorType),
            ("from", from?.ToUniversalTime().ToString("o")),
            ("to", to?.ToUniversalTime().ToString("o"))));

    // Shape shared by the command and undo responses.
    private sealed class CommandResponse
    {
        public CommandRecord? Command { get; set; }
        public CommandRecord? Undone { get; set; }
        public int UndoDepth { get; set; }
        public string? Error { get; set; }
    }

    // Lightweight connectivity probe used by the dashboard status pill
    // (Microsoft Docs, 2026).
    public async Task<bool> IsApiOnlineAsync()
    {
        try
        {
            var response = await _http.GetAsync("api/dashboard/summary");
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }
}

/* Reference List
Albahari, J. and Albahari, B., 2022. C# 10 in a nutshell: The definitive reference. Sebastopol: O'Reilly Media.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Call a web API from a .NET MAUI app. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/maui/data-cloud/local-web-services> [Accessed 13 September 2026].

Microsoft Docs, 2026. DeviceInfo class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/device/information> [Accessed 13 September 2026].
*/
