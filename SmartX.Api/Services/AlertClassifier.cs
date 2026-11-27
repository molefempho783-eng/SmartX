using SmartX.Api.Models;
using static System.FormattableString;

// Decides, at the moment a packet arrives, whether it is normal, a warning
// or a critical alert. Critical packets go to the priority queue
// (IIE, 2026).

namespace SmartX.Api.Services;

public static class AlertClassifier
{
    // Same thresholds as Part 1 so the dashboards agree (IIE, 2026).
    public const double MoistureCriticalLow = 20;
    public const double MoistureCriticalHigh = 90;
    public const double MoistureWarningLow = 25;
    public const double MoistureWarningHigh = 85;
    public const double WattageCritical = 500;
    public const double WattageWarning = 400;

    public static void Classify(TelemetryEnvelope env)
    {
        double v = env.NumericValue;

        if (env.SensorType.Equals("Moisture", StringComparison.OrdinalIgnoreCase))
        {
            if (v < MoistureCriticalLow)
                Set(env, AlertSeverity.Critical, Invariant($"Moisture critically low ({v:0.#}%)"), MoistureCriticalLow - v);
            else if (v > MoistureCriticalHigh)
                Set(env, AlertSeverity.Critical, Invariant($"Moisture critically high ({v:0.#}%)"), v - MoistureCriticalHigh);
            else if (v < MoistureWarningLow || v > MoistureWarningHigh)
                Set(env, AlertSeverity.Warning, Invariant($"Moisture drifting out of range ({v:0.#}%)"), 0);
        }
        else if (env.SensorType.Equals("Wattage", StringComparison.OrdinalIgnoreCase))
        {
            // Scaled to percent over the limit so a power spike and a
            // moisture drop can be ranked against each other.
            if (v > WattageCritical)
                Set(env, AlertSeverity.Critical, Invariant($"Power spike ({v:0} W)"), (v - WattageCritical) / WattageCritical * 100);
            else if (v > WattageWarning)
                Set(env, AlertSeverity.Warning, Invariant($"High power draw ({v:0} W)"), 0);
        }
    }

    private static void Set(TelemetryEnvelope env, AlertSeverity severity, string reason, double urgency)
    {
        env.Severity = severity;
        env.AlertReason = reason;
        env.Urgency = urgency;
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/
