// Heartbeat watchdog: every few seconds, any device that has not reported
// within the timeout is reported as disconnected. It deliberately reports
// the same dead devices on every pass; the AlertTracker's HashSet filters
// out the repeats (Microsoft Docs, 2026; IIE, 2026).

namespace SmartX.Api.Services;

public sealed class DeviceWatchdog : BackgroundService
{
    private readonly DeviceRegistry _registry;
    private readonly AlertTracker _alerts;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _interval;

    public DeviceWatchdog(DeviceRegistry registry, AlertTracker alerts, IConfiguration config)
    {
        _registry = registry;
        _alerts = alerts;
        _timeout = TimeSpan.FromSeconds(config.GetValue<int?>("Pipeline:DisconnectTimeoutSeconds") ?? 15);
        _interval = TimeSpan.FromSeconds(config.GetValue<int?>("Pipeline:WatchdogIntervalSeconds") ?? 5);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var mac in _registry.MarkStaleDevices(_timeout))
                    _alerts.MarkDisconnected(mac);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. PeriodicTimer class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.threading.periodictimer> [Accessed 19 October 2026].
*/
