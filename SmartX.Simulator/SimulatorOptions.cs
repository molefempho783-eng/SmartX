using System.Globalization;

// Command-line options for the device simulator (IIE, 2026).

namespace SmartX.Simulator;

public sealed class SimulatorOptions
{
    public string ApiBase { get; set; } = Environment.GetEnvironmentVariable("SMARTX_API") ?? "http://localhost:5000";
    public int IntervalMs { get; set; } = 1000;
    public int Zones { get; set; } = 3;
    public int SpikeEverySeconds { get; set; }
    public int StormSize { get; set; }
    public List<string> SilencedAtStart { get; } = new();
    public int DurationSeconds { get; set; }
    public bool Interactive { get; set; } = true;

    public static SimulatorOptions Parse(string[] args)
    {
        var options = new SimulatorOptions();

        for (int i = 0; i < args.Length; i++)
        {
            string name = args[i].ToLowerInvariant();

            string Value()
            {
                if (i + 1 >= args.Length)
                    throw new ArgumentException($"Missing value for {name}");
                i++;
                return args[i];
            }

            int Number() => int.Parse(Value(), CultureInfo.InvariantCulture);

            switch (name)
            {
                case "--api": options.ApiBase = Value(); break;
                case "--interval": options.IntervalMs = Math.Max(100, Number()); break;
                case "--zones": options.Zones = Math.Clamp(Number(), 1, 15); break;
                case "--spike-every": options.SpikeEverySeconds = Math.Max(0, Number()); break;
                case "--storm": options.StormSize = Math.Max(0, Number()); break;
                case "--disconnect": options.SilencedAtStart.Add(Value()); break;
                case "--duration": options.DurationSeconds = Math.Max(0, Number()); break;
                case "--no-keys": options.Interactive = false; break;
                default: throw new ArgumentException($"Unknown option '{args[i]}'");
            }
        }

        return options;
    }

    public static void PrintHelp()
    {
        Console.WriteLine("""
            Smart-X device simulator - sends HTTP telemetry to the API as if it came from ESP32 nodes.

            Usage: dotnet run --project SmartX.Simulator -- [options]

              --api <url>            API base address (default http://localhost:5000, or SMARTX_API env var)
              --interval <ms>        Time between readings from each device (default 1000)
              --zones <n>            Number of zones; each zone = moisture node + power meter + valve (default 3)
              --spike-every <s>      Inject a random critical spike every s seconds (default off)
              --storm <n>            5 s after start, flood n normal packets then send 1 critical spike
              --disconnect <mac>     Keep this device silent from the start (repeatable)
              --duration <s>         Stop after s seconds (default: run until Ctrl+C)
              --no-keys              Disable keyboard controls (used in Docker)
              --help                 Show this help

            Keys while running:
              S  power spike or moisture drop on a random device
              D  silence a random device (watchdog flags it after ~15 s)
              R  reconnect all silenced devices
              F  storm: 500 normal packets, then 1 critical spike
              Q  quit
            """);
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
