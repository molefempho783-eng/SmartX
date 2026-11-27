using SmartX.Api.Models;

// Background worker that drains the TelemetryPipeline one packet at a time
// and updates every Part 2 structure (Microsoft Docs, 2026; IIE, 2026).

namespace SmartX.Api.Services;

public sealed class TelemetryProcessor : BackgroundService
{
    private readonly TelemetryPipeline _pipeline;
    private readonly DeviceRegistry _registry;
    private readonly TelemetryHistory _history;
    private readonly AlertTracker _alerts;
    private readonly SensorStore _store;
    private readonly ILogger<TelemetryProcessor> _logger;

    // Simulated per-packet cost of a resource-constrained gateway. Without
    // it the queue empties too quickly to SEE the priority lane overtaking
    // a backlog. Set Pipeline:ProcessingDelayMs to 0 to turn it off.
    private readonly int _processingDelayMs;

    public TelemetryProcessor(
        TelemetryPipeline pipeline,
        DeviceRegistry registry,
        TelemetryHistory history,
        AlertTracker alerts,
        SensorStore store,
        IConfiguration config,
        ILogger<TelemetryProcessor> logger)
    {
        _pipeline = pipeline;
        _registry = registry;
        _history = history;
        _alerts = alerts;
        _store = store;
        _logger = logger;
        _processingDelayMs = Math.Max(0, config.GetValue<int?>("Pipeline:ProcessingDelayMs") ?? 10);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            TelemetryEnvelope env;
            try
            {
                env = await _pipeline.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                Process(env);
            }
            catch (Exception ex)
            {
                // One bad packet must never stop the whole pipeline.
                _logger.LogError(ex, "Failed to process packet {Sequence} from {Device}", env.Sequence, env.DeviceId);
            }

            if (_processingDelayMs > 0)
            {
                try { await Task.Delay(_processingDelayMs, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private void Process(TelemetryEnvelope env)
    {
        // 1. Dictionary: O(1) device update.
        bool cameBack = _registry.RecordPacket(env);

        // 2. HashSet: a silent node that talks again is no longer disconnected.
        if (cameBack)
            _alerts.MarkReconnected(env.DeviceId);

        // 3. SortedDictionary: timeline stays in timestamp order.
        _history.Add(env);

        // 4. HashSet: raise / clear unique fault states.
        _alerts.Evaluate(env);

        // 5. Part 1 telemetry log, so the existing dashboard keeps working.
        _store.RecordLine(env.ToLogLine());

        _pipeline.MarkProcessed(env);

        if (env.Lane == QueueLane.Priority)
        {
            _logger.LogWarning("PRIORITY {Device} {Reason} - jumped ahead of {Jumped} queued packets",
                env.DeviceId, env.AlertReason, env.JumpedAhead);
        }
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Background tasks with hosted services in ASP.NET Core. [online] Available at: <https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services> [Accessed 19 October 2026].
*/
