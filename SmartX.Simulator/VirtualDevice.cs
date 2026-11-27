// A simulated ESP32 node. Each zone of the hydroponic facility has three:
// a soil-moisture sensor, a power meter and an irrigation valve (IIE, 2026).

namespace SmartX.Simulator;

public enum DeviceKind
{
    MoistureNode,
    PowerMeter,
    ValveActuator
}

public sealed class VirtualDevice
{
    public required string Mac { get; init; }
    public required string Location { get; init; }
    public required string Category { get; init; }
    public required DeviceKind Kind { get; init; }
    public required int Zone { get; init; }

    // A silenced device stops sending, like a node that lost power or Wi-Fi.
    public bool Silenced { get; set; }

    // Moisture node state (%).
    public double Moisture { get; set; }

    // Power meter state.
    public int BaseWatts { get; set; }
    public bool SpikeNext { get; set; }

    // Valve state.
    public bool ValveOpen { get; set; }

    // Smart relay on the power meter - feeds the irrigation pump.
    public bool RelayOn { get; set; } = true;

    // Operator overrides read from the API (null = automatic).
    public bool? ValveOverride { get; set; }
    public bool? RelayOverride { get; set; }
}

// The three devices of one zone.
public sealed record ZoneDevices(VirtualDevice Moisture, VirtualDevice Meter, VirtualDevice Valve);

public static class Fleet
{
    // 24:6F:28 is an Espressif (ESP32 manufacturer) OUI prefix, so the MACs
    // look like real ESP32 boards (IEEE, 2016).
    public static List<ZoneDevices> Build(int zones, Random rng)
    {
        var fleet = new List<ZoneDevices>();

        for (int z = 1; z <= zones; z++)
        {
            string area = $"Facility A > Zone {z}";

            fleet.Add(new ZoneDevices(
                new VirtualDevice
                {
                    Mac = $"24:6F:28:{z:X2}:00:01",
                    Location = $"{area} > Grow Bed",
                    Category = "Environmental",
                    Kind = DeviceKind.MoistureNode,
                    Zone = z,
                    Moisture = 45 + rng.NextDouble() * 25
                },
                new VirtualDevice
                {
                    Mac = $"24:6F:28:{z:X2}:00:02",
                    Location = $"{area} > Pump Room",
                    Category = "Power Consumption",
                    Kind = DeviceKind.PowerMeter,
                    Zone = z,
                    BaseWatts = 120 + rng.Next(0, 160)
                },
                new VirtualDevice
                {
                    Mac = $"24:6F:28:{z:X2}:00:03",
                    Location = $"{area} > Irrigation Line",
                    Category = "Actuator",
                    Kind = DeviceKind.ValveActuator,
                    Zone = z
                }));
        }

        return fleet;
    }
}

/* Reference List
IEEE, 2016. Guidelines for use of extended unique identifier (EUI), organizationally unique identifier (OUI), and company ID (CID). New York: IEEE Standards Association.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
