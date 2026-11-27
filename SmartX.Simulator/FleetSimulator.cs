using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

// Runs the simulated fleet: simple physics per zone, readings sent over HTTP
// every tick, plus fault injection (spikes, disconnects, packet storms) to
// exercise the API's queues and sets (IIE, 2026).

namespace SmartX.Simulator;

public sealed class FleetSimulator
{
    private readonly List<ZoneDevices> _zones;
    private readonly List<VirtualDevice> _all;
    private readonly SmartXClient _client;
    private readonly SimulatorOptions _options;
    private readonly Random _rng;

    // Key presses are queued by the input thread and handled on the main
    // loop, so only one thread ever changes device state.
    private readonly ConcurrentQueue<char> _keys = new();

    public FleetSimulator(List<ZoneDevices> zones, SmartXClient client, SimulatorOptions options, Random rng)
    {
        _zones = zones;
        _all = zones.SelectMany(z => new[] { z.Moisture, z.Meter, z.Valve }).ToList();
        _client = client;
        _options = options;
        _rng = rng;
    }

    public async Task RunAsync(CancellationTokenSource cts)
    {
        var ct = cts.Token;

        if (_options.Interactive && !Console.IsInputRedirected)
            _ = Task.Run(() => ReadKeysAsync(cts));

        Console.WriteLine($"Simulating {_all.Count} devices in {_zones.Count} zones, one reading each every {_options.IntervalMs} ms.");
        if (_options.Interactive && !Console.IsInputRedirected)
            Console.WriteLine("Keys: [S] spike  [D] disconnect  [R] reconnect all  [F] storm  [Q] quit");
        Console.WriteLine();

        var started = DateTime.UtcNow;
        var lastSpike = started;
        var lastStatus = started;
        bool stormPending = _options.StormSize > 0;

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_options.IntervalMs));

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                var now = DateTime.UtcNow;

                while (_keys.TryDequeue(out char key))
                    await HandleKeyAsync(key, ct);

                if (_options.SpikeEverySeconds > 0 && (now - lastSpike).TotalSeconds >= _options.SpikeEverySeconds)
                {
                    InjectSpike();
                    lastSpike = now;
                }

                if (stormPending && (now - started).TotalSeconds >= 5)
                {
                    stormPending = false;
                    await RunStormAsync(_options.StormSize, ct);
                }

                await ApplyOverridesAsync(ct);
                StepPhysics();
                await SendReadingsAsync(ct);

                if ((now - lastStatus).TotalSeconds >= 5)
                {
                    await PrintStatusAsync(ct);
                    lastStatus = now;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C, Q or --duration reached.
        }

        Console.WriteLine();
        Console.WriteLine($"Stopped. Sent {_client.Sent} packets ({_client.PriorityAccepted} went to the priority lane), {_client.Failed} failed.");
    }

    // ---------------------------------------------------------------- physics

    // Devices poll the gateway for operator overrides, the way real nodes
    // would check for pending commands (IIE, 2026).
    private async Task ApplyOverridesAsync(CancellationToken ct)
    {
        var overrides = await _client.GetOverridesAsync(ct);
        if (overrides is null) return;   // API unreachable - keep last known state

        foreach (var (_, meter, valve) in _zones)
        {
            bool? valveState = Lookup(overrides, valve.Mac, "Valve");
            if (valveState != valve.ValveOverride)
            {
                valve.ValveOverride = valveState;
                WriteColoured(ConsoleColor.Magenta, $"> Command received: valve {valve.Mac} -> {Describe(valveState, "OPEN", "CLOSED")}");
            }

            bool? relayState = Lookup(overrides, meter.Mac, "Relay");
            if (relayState != meter.RelayOverride)
            {
                meter.RelayOverride = relayState;
                WriteColoured(ConsoleColor.Magenta, $"> Command received: relay {meter.Mac} -> {Describe(relayState, "ON", "OFF")}");
            }
        }

        static bool? Lookup(Dictionary<string, Dictionary<string, bool>> all, string mac, string actuator) =>
            all.TryGetValue(mac, out var forDevice) && forDevice.TryGetValue(actuator, out bool state) ? state : null;

        static string Describe(bool? state, string on, string off) => state switch
        {
            true => on,
            false => off,
            _ => "AUTOMATIC"
        };
    }

    private void StepPhysics()
    {
        foreach (var (moisture, meter, valve) in _zones)
        {
            // The valve's own firmware runs a simple hysteresis controller:
            // open below 28 %, close above 70 %. An operator override wins
            // over the controller. A silenced valve is frozen.
            if (!valve.Silenced)
            {
                if (valve.ValveOverride is bool forced) valve.ValveOpen = forced;
                else if (moisture.Moisture < 28) valve.ValveOpen = true;
                else if (moisture.Moisture > 70) valve.ValveOpen = false;
            }

            // The pump only runs if its relay has power.
            meter.RelayOn = meter.RelayOverride ?? true;
            bool watering = valve.ValveOpen && meter.RelayOn;

            // Water in while irrigating, evaporation otherwise.
            moisture.Moisture += watering ? 0.9 : -(0.12 + _rng.NextDouble() * 0.15);
            moisture.Moisture += (_rng.NextDouble() - 0.5) * 0.6;
            moisture.Moisture = Math.Clamp(moisture.Moisture, 0, 100);
        }
    }

    private int ReadWatts(VirtualDevice meter, bool pumpRunning)
    {
        // Relay off: only the meter's own standby draw.
        if (!meter.RelayOn)
        {
            meter.SpikeNext = false;
            return 3 + _rng.Next(0, 6);
        }

        if (meter.SpikeNext)
        {
            meter.SpikeNext = false;
            return 650 + _rng.Next(0, 300);
        }

        // The irrigation pump draws extra power while its valve is open.
        return meter.BaseWatts + (pumpRunning ? 180 : 0) + _rng.Next(-25, 26);
    }

    // ---------------------------------------------------------------- sending

    private async Task SendReadingsAsync(CancellationToken ct)
    {
        var sends = new List<Task<(VirtualDevice Device, string Reading, string? Lane)>>();

        foreach (var (moisture, meter, valve) in _zones)
        {
            if (!moisture.Silenced)
            {
                float m = (float)Math.Round(moisture.Moisture, 1);
                sends.Add(Send(moisture, Invariant($"Moisture={m}%"), _client.SendMoistureAsync(moisture.Mac, m, ct)));
            }

            if (!meter.Silenced)
            {
                int w = ReadWatts(meter, valve.ValveOpen && meter.RelayOn);
                sends.Add(Send(meter, $"Wattage={w}W", _client.SendPowerAsync(meter.Mac, w, ct)));
                sends.Add(Send(meter, $"Relay={(meter.RelayOn ? "On" : "Off")}", _client.SendRelayAsync(meter.Mac, meter.RelayOn, ct)));
            }

            if (!valve.Silenced)
                sends.Add(Send(valve, $"Valve={(valve.ValveOpen ? "Open" : "Closed")}", _client.SendValveAsync(valve.Mac, valve.ValveOpen, ct)));
        }

        foreach (var (device, reading, lane) in await Task.WhenAll(sends))
        {
            if (lane == "Priority")
                WriteColoured(ConsoleColor.Red, $"  PRIORITY  {device.Mac}  {reading}  ({device.Location})");
        }

        static async Task<(VirtualDevice, string, string?)> Send(VirtualDevice d, string reading, Task<string?> request)
            => (d, reading, await request);
    }

    // ---------------------------------------------------------------- faults

    private void InjectSpike()
    {
        var zone = _zones[_rng.Next(_zones.Count)];

        if (_rng.Next(2) == 0)
        {
            zone.Meter.SpikeNext = true;
            WriteColoured(ConsoleColor.Yellow, $"> Injecting power spike on {zone.Meter.Mac} (Zone {zone.Meter.Zone})");
        }
        else
        {
            // Sudden drop, e.g. a burst irrigation pipe. The valve controller
            // then opens and moisture recovers over the next few readings.
            zone.Moisture.Moisture = 8 + _rng.NextDouble() * 7;
            WriteColoured(ConsoleColor.Yellow, $"> Injecting moisture drop on {zone.Moisture.Mac} (Zone {zone.Moisture.Zone})");
        }
    }

    private void SilenceRandomDevice()
    {
        var online = _all.Where(d => !d.Silenced).ToList();
        if (online.Count == 0)
        {
            Console.WriteLine("> All devices are already silent.");
            return;
        }

        var device = online[_rng.Next(online.Count)];
        device.Silenced = true;
        WriteColoured(ConsoleColor.Yellow, $"> {device.Mac} ({device.Kind}) went silent - the API watchdog should flag it within ~15 s");
    }

    private void ReconnectAll()
    {
        int count = 0;
        foreach (var d in _all.Where(d => d.Silenced))
        {
            d.Silenced = false;
            count++;
        }
        WriteColoured(ConsoleColor.Green, $"> Reconnected {count} device(s)");
    }

    public void Silence(string mac)
    {
        var device = _all.FirstOrDefault(d => d.Mac.Equals(mac.Trim().Replace('-', ':'), StringComparison.OrdinalIgnoreCase));
        if (device is null)
        {
            Console.WriteLine($"Unknown device {mac}. Simulated MACs: {string.Join(", ", _all.Select(d => d.Mac))}");
            return;
        }

        device.Silenced = true;
        Console.WriteLine($"{device.Mac} starts silent (simulated disconnect).");
    }

    // Floods the API with normal packets, then sends ONE critical spike while
    // the standard queue is still backed up. The API's stats should show the
    // spike was processed ahead of the backlog (IIE, 2026).
    private async Task RunStormAsync(int size, CancellationToken ct)
    {
        WriteColoured(ConsoleColor.Cyan, $"> STORM: sending {size} normal packets as fast as possible...");

        var nodes = _zones.Select(z => z.Moisture).ToList();
        var sw = Stopwatch.StartNew();

        await Parallel.ForEachAsync(
            Enumerable.Range(0, size),
            new ParallelOptions { MaxDegreeOfParallelism = 32, CancellationToken = ct },
            async (i, token) =>
            {
                var node = nodes[i % nodes.Count];
                await _client.SendMoistureAsync(node.Mac, 50f + i % 10, token);
            });

        sw.Stop();
        var before = await _client.GetStatsAsync(ct);
        long backlog = ReadLong(before, "pipeline", "standardDepth");

        var meter = _zones[0].Meter;
        int spike = 900 + _rng.Next(0, 80);
        string? lane = await _client.SendPowerAsync(meter.Mac, spike, ct);

        WriteColoured(ConsoleColor.Cyan,
            $"> Storm sent in {sw.ElapsedMilliseconds} ms. Standard queue backlog: {backlog}. " +
            $"Critical {spike} W spike from {meter.Mac} went into the {lane ?? "?"} lane.");

        await Task.Delay(1000, ct);
        var after = await _client.GetStatsAsync(ct);
        WriteColoured(ConsoleColor.Cyan,
            $"> 1 s later: standard queue still has {ReadLong(after, "pipeline", "standardDepth")} waiting, " +
            $"priority queue {ReadLong(after, "pipeline", "priorityDepth")}, " +
            $"critical bypasses so far: {ReadLong(after, "pipeline", "criticalBypasses")}. " +
            "Check GET /api/stream/recent for 'jumpedAhead'.");
    }

    // ---------------------------------------------------------------- console

    private async Task HandleKeyAsync(char key, CancellationToken ct)
    {
        switch (char.ToUpperInvariant(key))
        {
            case 'S': InjectSpike(); break;
            case 'D': SilenceRandomDevice(); break;
            case 'R': ReconnectAll(); break;
            case 'F': await RunStormAsync(500, ct); break;
        }
    }

    private async Task ReadKeysAsync(CancellationTokenSource cts)
    {
        try
        {
            while (!cts.IsCancellationRequested)
            {
                if (Console.KeyAvailable)
                {
                    char c = Console.ReadKey(intercept: true).KeyChar;
                    if (char.ToUpperInvariant(c) == 'Q')
                    {
                        cts.Cancel();
                        return;
                    }
                    _keys.Enqueue(c);
                }
                else
                {
                    await Task.Delay(50);
                }
            }
        }
        catch (InvalidOperationException)
        {
            // No interactive console available - keys are simply disabled.
        }
    }

    private async Task PrintStatusAsync(CancellationToken ct)
    {
        var stats = await _client.GetStatsAsync(ct);
        string api = stats is null
            ? "API stats unavailable"
            : $"queue std={ReadLong(stats, "pipeline", "standardDepth")} pri={ReadLong(stats, "pipeline", "priorityDepth")} | " +
              $"bypasses {ReadLong(stats, "pipeline", "criticalBypasses")} | " +
              $"faults {ReadLong(stats, "alerts", "activeFaults")} | " +
              $"offline {ReadLong(stats, "alerts", "disconnected")} | " +
              $"duplicates suppressed {ReadLong(stats, "alerts", "duplicatesSuppressed")}";

        int silent = _all.Count(d => d.Silenced);
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] sent {_client.Sent} (priority {_client.PriorityAccepted}, failed {_client.Failed}, silent devices {silent}) | {api}");
    }

    private static long ReadLong(JsonElement? root, string section, string property)
    {
        if (root is { } r &&
            r.TryGetProperty(section, out var s) &&
            s.TryGetProperty(property, out var p) &&
            p.TryGetInt64(out long value))
            return value;
        return 0;
    }

    private static readonly object ConsoleGate = new();

    private static void WriteColoured(ConsoleColor colour, string text)
    {
        lock (ConsoleGate)
        {
            var old = Console.ForegroundColor;
            Console.ForegroundColor = colour;
            Console.WriteLine(text);
            Console.ForegroundColor = old;
        }
    }

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Parallel.ForEachAsync method. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.parallel.foreachasync> [Accessed 19 October 2026].
*/
