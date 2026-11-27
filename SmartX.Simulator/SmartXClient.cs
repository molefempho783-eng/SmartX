using System.Net.Http.Json;
using System.Text.Json;

// Thin HTTP client: the simulator talks to the API exactly the way a real
// device would, through the public REST endpoints (Microsoft Docs, 2026).

namespace SmartX.Simulator;

// Same JSON shape as the API's TelemetryPacket<T> (IIE, 2026).
public sealed record TelemetryPayload<T>(string DeviceId, string SensorType, T Value, DateTime Timestamp, string Unit);

public sealed class SmartXClient
{
    private readonly HttpClient _http;
    private long _sent, _failed, _priority;

    public SmartXClient(HttpClient http) => _http = http;

    public long Sent => Interlocked.Read(ref _sent);
    public long Failed => Interlocked.Read(ref _failed);
    public long PriorityAccepted => Interlocked.Read(ref _priority);

    public async Task WaitForApiAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var response = await _http.GetAsync("api/dashboard/summary", ct);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }

            Console.WriteLine($"Waiting for API at {_http.BaseAddress} ...");
            await Task.Delay(2000, ct);
        }
    }

    public async Task<bool> RegisterAsync(VirtualDevice device, CancellationToken ct)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync("api/sensors/register", new
            {
                macAddress = device.Mac,
                location = device.Location,
                category = device.Category
            }, ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public Task<string?> SendMoistureAsync(string mac, float value, CancellationToken ct) =>
        PostAsync("api/telemetry/moisture", new TelemetryPayload<float>(mac, "Moisture", value, DateTime.UtcNow, "%"), ct);

    public Task<string?> SendPowerAsync(string mac, int watts, CancellationToken ct) =>
        PostAsync("api/telemetry/power", new TelemetryPayload<int>(mac, "Wattage", watts, DateTime.UtcNow, "W"), ct);

    public Task<string?> SendValveAsync(string mac, bool open, CancellationToken ct) =>
        PostAsync("api/telemetry/valve", new TelemetryPayload<bool>(mac, "Valve", open, DateTime.UtcNow, ""), ct);

    // The bool endpoint accepts any on/off sensor type, so relays use it too.
    public Task<string?> SendRelayAsync(string mac, bool on, CancellationToken ct) =>
        PostAsync("api/telemetry/valve", new TelemetryPayload<bool>(mac, "Relay", on, DateTime.UtcNow, ""), ct);

    // Active operator overrides: MAC -> (actuator -> state).
    public async Task<Dictionary<string, Dictionary<string, bool>>?> GetOverridesAsync(CancellationToken ct)
    {
        try
        {
            return await _http.GetFromJsonAsync<Dictionary<string, Dictionary<string, bool>>>("api/commands/overrides", ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    // Returns the lane the API put the packet in ("Standard" / "Priority"),
    // or null if the request failed.
    private async Task<string?> PostAsync<T>(string route, TelemetryPayload<T> payload, CancellationToken ct)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(route, payload, ct);
            if (!response.IsSuccessStatusCode)
            {
                Interlocked.Increment(ref _failed);
                return null;
            }

            Interlocked.Increment(ref _sent);

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            string? lane = doc.RootElement.TryGetProperty("lane", out var l) ? l.GetString() : null;

            if (lane == "Priority")
                Interlocked.Increment(ref _priority);

            return lane;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            Interlocked.Increment(ref _failed);
            return null;
        }
    }

    public async Task<JsonElement?> GetStatsAsync(CancellationToken ct)
    {
        try
        {
            return await _http.GetFromJsonAsync<JsonElement>("api/stream/stats", ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Make HTTP requests with the HttpClient class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/http/httpclient> [Accessed 19 October 2026].
*/
