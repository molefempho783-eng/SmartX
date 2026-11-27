using SmartX.Simulator;

// Smart-X device simulator (Part 2). Registers a fleet of virtual ESP32
// nodes and streams their telemetry to the API over HTTP, the same way real
// hardware would (IIE, 2026).

if (args.Any(a => a is "--help" or "-h" or "/?"))
{
    SimulatorOptions.PrintHelp();
    return 0;
}

SimulatorOptions options;
try
{
    options = SimulatorOptions.Parse(args);
}
catch (Exception ex) when (ex is ArgumentException or FormatException)
{
    Console.Error.WriteLine(ex.Message);
    SimulatorOptions.PrintHelp();
    return 1;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;   // let the loop finish cleanly and print a summary
    cts.Cancel();
};
if (options.DurationSeconds > 0)
    cts.CancelAfter(TimeSpan.FromSeconds(options.DurationSeconds));

using var http = new HttpClient
{
    BaseAddress = new Uri(options.ApiBase.TrimEnd('/') + "/"),
    Timeout = TimeSpan.FromSeconds(10)
};
var client = new SmartXClient(http);

// Fixed seed so every demo run behaves the same way.
var rng = new Random(7312);
var zones = Fleet.Build(options.Zones, rng);
var simulator = new FleetSimulator(zones, client, options, rng);

foreach (var mac in options.SilencedAtStart)
    simulator.Silence(mac);

try
{
    await client.WaitForApiAsync(cts.Token);

    foreach (var device in zones.SelectMany(z => new[] { z.Moisture, z.Meter, z.Valve }))
    {
        bool ok = await client.RegisterAsync(device, cts.Token);
        Console.WriteLine($"{(ok ? "Registered" : "FAILED to register")} {device.Mac,-18} {device.Category,-18} {device.Location}");
    }
}
catch (OperationCanceledException)
{
    return 0;
}

Console.WriteLine();
await simulator.RunAsync(cts);
return 0;

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
