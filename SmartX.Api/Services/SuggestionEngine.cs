using SmartX.Api.Models;
using static System.FormattableString;

// Predictive Action and Recommendation Engine (IIE, 2026).
//
// 1. PATTERN ANALYSIS - every new alert is a "trigger". Every operator
//    action (command, search, opening a device) that happens within three
//    minutes of a trigger is counted against it in a transition table:
//
//        trigger -> (action -> count)      Dictionary<string, Dictionary<string,int>>
//
//    confidence(action | trigger) = count / times the trigger happened.
//    This is a first-order association rule / Markov-style transition count
//    (Agrawal, Imielinski and Swami, 1993; Sedgewick and Wayne, 2011).
//
// 2. ALGORITHMIC SUGGESTION - when the same trigger is active again, the
//    learned follow-ups are offered BEFORE the operator searches for them.
//    Rule-based defaults cover triggers nothing has been learned for yet, and
//    a least-squares trend line predicts moisture alerts before they happen.
//
// 3. RANKING - all candidate insights go into a PriorityQueue ordered by
//    score, and a HashSet removes duplicates, so the dashboard always gets
//    the most important handful first.

namespace SmartX.Api.Services;

public sealed class SuggestionEngine
{
    private static readonly TimeSpan FollowUpWindow = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan RecentTriggerWindow = TimeSpan.FromSeconds(90);
    private const int MinOccurrences = 2;
    private const double MinConfidence = 0.3;

    private readonly object _gate = new();

    // How many times each trigger has happened.
    private readonly Dictionary<string, int> _triggerCounts = new(StringComparer.Ordinal);

    // trigger -> follow-up action -> count (the learned transition table).
    private readonly Dictionary<string, Dictionary<string, int>> _followUps = new(StringComparer.Ordinal);

    // Action key -> how to describe / replay it.
    private readonly Dictionary<string, LearnedAction> _actions = new(StringComparer.Ordinal);

    // Triggers recent enough that a new action can be linked to them.
    private readonly Queue<TriggerOccurrence> _recentTriggers = new();

    // Search history: query -> how often it was searched.
    private readonly Dictionary<string, int> _searchCounts = new(StringComparer.OrdinalIgnoreCase);

    private readonly DeviceRegistry _registry;
    private readonly AlertTracker _alerts;
    private readonly TelemetryHistory _history;

    public SuggestionEngine(DeviceRegistry registry, AlertTracker alerts, TelemetryHistory history)
    {
        _registry = registry;
        _alerts = alerts;
        _history = history;
        _alerts.AlertRaised += OnAlertRaised;
    }

    // ------------------------------------------------------------ learning

    // Trigger keys look like "Moisture:24:6F:28:01:00:01" or "Offline:24:6F:28:02:00:03".
    public static string TriggerKey(string kind, string mac) => $"{kind}:{mac}";

    private static (string Kind, string Mac) SplitTrigger(string key)
    {
        int colon = key.IndexOf(':');
        return colon < 0 ? (key, string.Empty) : (key[..colon], key[(colon + 1)..]);
    }

    private void OnAlertRaised(AlertEvent evt)
    {
        string? key = evt.Type switch
        {
            "FaultRaised" => TriggerKey(evt.SensorType ?? "Sensor", evt.DeviceId),
            "Disconnected" => TriggerKey("Offline", evt.DeviceId),
            _ => null
        };
        if (key is null) return;

        lock (_gate)
        {
            _triggerCounts[key] = _triggerCounts.GetValueOrDefault(key) + 1;
            _recentTriggers.Enqueue(new TriggerOccurrence(evt.Timestamp, key));
            TrimTriggers(DateTime.UtcNow);
        }
    }

    public void RecordCommand(CommandRecord record, CommandRequest request, string actuator)
    {
        string target = request.AllDevices ? "ALL" : MacKey.Normalize(request.DeviceId);
        string state = request.State switch { true => "On", false => "Off", _ => "Auto" };

        var replay = new CommandRequest
        {
            DeviceId = request.AllDevices ? null : target,
            Actuator = actuator,
            State = request.State,
            AllDevices = request.AllDevices,
            Source = "Suggestion"
        };

        RecordAction(new LearnedAction($"cmd|{target}|{actuator}|{state}", record.Description, replay,
                                       request.AllDevices ? null : target, null));
    }

    public void RecordSearch(string? query)
    {
        string q = (query ?? string.Empty).Trim().ToLowerInvariant();
        if (q.Length == 0) return;

        lock (_gate)
            _searchCounts[q] = _searchCounts.GetValueOrDefault(q) + 1;

        RecordAction(new LearnedAction($"search|{q}", $"Search for \"{q}\"", null, null, q));
    }

    public void RecordView(string mac)
    {
        string key = MacKey.Normalize(mac);
        if (key.Length == 0) return;
        RecordAction(new LearnedAction($"view|{key}", $"Inspect {key}", null, key, null));
    }

    private void RecordAction(LearnedAction action)
    {
        lock (_gate)
        {
            _actions[action.Key] = action;
            TrimTriggers(DateTime.UtcNow);

            foreach (var occurrence in _recentTriggers)
            {
                // The HashSet makes sure repeating the same action (e.g. pressing
                // Search three times) counts once per alert, not three times.
                if (!occurrence.CountedActions.Add(action.Key))
                    continue;

                if (!_followUps.TryGetValue(occurrence.Key, out var follow))
                {
                    follow = new Dictionary<string, int>(StringComparer.Ordinal);
                    _followUps.Add(occurrence.Key, follow);
                }

                follow[action.Key] = follow.GetValueOrDefault(action.Key) + 1;
            }
        }
    }

    // Must be called inside the lock.
    private void TrimTriggers(DateTime now)
    {
        while (_recentTriggers.TryPeek(out var oldest) && now - oldest.At > FollowUpWindow)
            _recentTriggers.Dequeue();
    }

    // ------------------------------------------------------------ suggesting

    public List<Insight> GetInsights(int max = 8)
    {
        var disconnected = _alerts.GetDisconnected();
        var faults = _alerts.GetSnapshot(1).ActiveFaults;
        var devices = _registry.All(disconnected);
        var byMac = devices.ToDictionary(d => d.Mac, StringComparer.Ordinal);

        // Max-heap: highest score is dequeued first (Microsoft Docs, 2026).
        var ranked = new PriorityQueue<Insight, double>(Comparer<double>.Create((a, b) => b.CompareTo(a)));
        var offered = new HashSet<string>(StringComparer.Ordinal);

        void Offer(Insight insight)
        {
            if (offered.Add(insight.Id))
                ranked.Enqueue(insight, insight.Score);
        }

        // Which triggers are "live": still-active faults, offline nodes, and
        // anything raised in the last 90 s (a power spike clears on the very
        // next reading, but the operator still needs to react to it).
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fault in faults)
        {
            var parts = fault.Split('|');
            if (parts.Length == 2) live.Add(TriggerKey(parts[1], parts[0]));
        }
        foreach (var mac in disconnected)
            live.Add(TriggerKey("Offline", mac));

        lock (_gate)
        {
            var now = DateTime.UtcNow;
            foreach (var occurrence in _recentTriggers)
                if (now - occurrence.At <= RecentTriggerWindow)
                    live.Add(occurrence.Key);

            // 1) Learned follow-ups, else 2) rule-based recommendation.
            foreach (var trigger in live)
            {
                var (kind, mac) = SplitTrigger(trigger);
                bool learned = false;

                if (_followUps.TryGetValue(trigger, out var follow) &&
                    _triggerCounts.TryGetValue(trigger, out int total) && total > 0)
                {
                    foreach (var (actionKey, count) in follow.OrderByDescending(p => p.Value).Take(3))
                    {
                        double confidence = Math.Min(1.0, (double)count / total);
                        if (count < MinOccurrences || confidence < MinConfidence) continue;
                        if (!_actions.TryGetValue(actionKey, out var action)) continue;

                        learned = true;
                        Offer(new Insight(
                            $"learned|{trigger}|{actionKey}",
                            "Learned",
                            action.Label,
                            $"You did this {count} of the {total} times {DescribeTrigger(kind, mac)}.",
                            Math.Round(60 + 40 * confidence, 1),
                            Math.Round(confidence, 2),
                            action.DeviceId ?? mac,
                            action.Command,
                            action.Search));
                    }
                }

                if (!learned)
                {
                    var rule = Recommend(kind, mac, byMac, devices);
                    if (rule is not null) Offer(rule);
                }
            }

            // 3) Watchlist from search history.
            foreach (var (query, count) in _searchCounts.Where(p => p.Value >= 3).OrderByDescending(p => p.Value).Take(2))
            {
                var matches = _registry.Search(query, null, null, disconnected);
                var attention = matches.Where(m => m.Severity != AlertSeverity.Normal || !m.IsOnline).ToList();
                if (attention.Count == 0) continue;

                Offer(new Insight(
                    $"watch|{query}",
                    "Watchlist",
                    $"\"{query}\": {attention.Count} device(s) need attention",
                    $"You have searched \"{query}\" {count} times. {attention.Count} of the {matches.Count} matching devices have alerts right now.",
                    20 + attention.Count * 5,
                    null,
                    attention[0].Mac,
                    null,
                    query));
            }
        }

        // 4) Trend predictions (TelemetryHistory has its own lock).
        foreach (var device in devices)
        {
            var insight = PredictMoisture(device, devices);
            if (insight is not null) Offer(insight);
        }

        var result = new List<Insight>();
        while (result.Count < max && ranked.TryDequeue(out var next, out _))
            result.Add(next);
        return result;
    }

    // Read-only view of the transition table, for the demo / README.
    public List<LearnedPattern> GetPatterns()
    {
        lock (_gate)
        {
            return _triggerCounts
                .OrderByDescending(t => t.Value)
                .Select(t => new LearnedPattern(
                    t.Key,
                    t.Value,
                    _followUps.TryGetValue(t.Key, out var follow)
                        ? follow.OrderByDescending(f => f.Value)
                                .Select(f => new LearnedFollowUp(
                                    _actions.TryGetValue(f.Key, out var a) ? a.Label : f.Key,
                                    f.Value,
                                    Math.Round(Math.Min(1.0, (double)f.Value / t.Value), 2)))
                                .ToList()
                        : new List<LearnedFollowUp>()))
                .ToList();
        }
    }

    private static string DescribeTrigger(string kind, string mac) => kind == "Offline"
        ? $"after {mac} went offline"
        : $"after a {kind.ToLowerInvariant()} alert on {mac}";

    // Rule-based defaults for when nothing has been learned yet.
    private static Insight? Recommend(string kind, string mac, Dictionary<string, DeviceSnapshot> byMac, List<DeviceSnapshot> devices)
    {
        byMac.TryGetValue(mac, out var device);
        string where = device?.Location ?? "unknown location";

        switch (kind)
        {
            case "Moisture":
            {
                double? value = device is not null && device.LatestReadings.TryGetValue("Moisture", out double v) ? v : null;
                var valve = device is null ? null : SameZone(device, devices, "Actuator");
                bool tooWet = value > AlertClassifier.MoistureCriticalHigh;

                return new Insight(
                    $"rule|{kind}|{mac}",
                    "Recommended",
                    valve is null
                        ? $"Check irrigation for {mac}"
                        : $"{(tooWet ? "Close" : "Open")} valve {valve.Mac}",
                    Invariant($"Moisture at {where} is {value ?? 0:0.#}%.") +
                        (valve is null ? " No valve found in the same zone." : $" Valve {valve.Mac} feeds the same zone."),
                    45,
                    null,
                    valve?.Mac ?? mac,
                    valve is null ? null : new CommandRequest { DeviceId = valve.Mac, Actuator = "Valve", State = !tooWet, Source = "Suggestion" },
                    null);
            }

            case "Wattage":
                return new Insight(
                    $"rule|{kind}|{mac}",
                    "Recommended",
                    $"Switch off relay on {mac}",
                    $"Power spike at {where}. Cutting the relay protects the pump until the cause is found.",
                    50,
                    null,
                    mac,
                    new CommandRequest { DeviceId = mac, Actuator = "Relay", State = false, Source = "Suggestion" },
                    null);

            case "Offline":
            {
                string silentFor = device?.LastSeen is { } seen
                    ? $"{(DateTime.UtcNow - seen).TotalSeconds:0}s"
                    : "a while";
                return new Insight(
                    $"rule|{kind}|{mac}",
                    "Recommended",
                    $"Inspect {mac} - no data for {silentFor}",
                    $"Node at {where} stopped reporting. Check its power supply and Wi-Fi signal.",
                    35,
                    null,
                    mac,
                    null,
                    null);
            }

            default:
                return null;
        }
    }

    // Least-squares slope over the last 30 readings. If moisture is falling
    // fast enough to cross the critical line within two minutes - and the
    // zone's valve is not already open - warn now (Montgomery and Runger, 2014).
    private Insight? PredictMoisture(DeviceSnapshot device, List<DeviceSnapshot> devices)
    {
        if (!device.IsOnline || device.Severity == AlertSeverity.Critical ||
            !device.LatestReadings.TryGetValue("Moisture", out double current) ||
            current > 35 || current <= AlertClassifier.MoistureCriticalLow)
            return null;

        var series = _history.Query(device.Mac, "Moisture", null, null, 30);
        if (!series.TryGetValue("Moisture", out var points) || points.Count < 10)
            return null;

        double slope = Slope(points);          // % per second
        if (slope >= -0.02) return null;

        double eta = (current - AlertClassifier.MoistureCriticalLow) / -slope;
        if (eta > 120) return null;

        var valve = SameZone(device, devices, "Actuator");
        if (valve is not null && valve.Actuators.TryGetValue("Valve", out bool open) && open)
            return null;                        // already irrigating

        return new Insight(
            $"trend|{device.Mac}",
            "Predicted",
            Invariant($"{device.Mac} will drop below 20% in ~{eta:0}s"),
            Invariant($"Moisture is {current:0.#}% and falling {-slope * 60:0.#}%/min at {device.Location}.") +
                (valve is null ? string.Empty : $" Opening valve {valve.Mac} now would prevent the alert."),
            Math.Round(30 + (120 - eta) / 4, 1),
            null,
            device.Mac,
            valve is null ? null : new CommandRequest { DeviceId = valve.Mac, Actuator = "Valve", State = true, Source = "Suggestion" },
            null);
    }

    private static double Slope(List<HistoryPoint> points)
    {
        DateTime t0 = points[0].Timestamp;
        double n = points.Count, sumX = 0, sumY = 0, sumXY = 0, sumXX = 0;

        foreach (var p in points)
        {
            double x = (p.Timestamp - t0).TotalSeconds;
            sumX += x;
            sumY += p.Value;
            sumXY += x * p.Value;
            sumXX += x * x;
        }

        double denominator = n * sumXX - sumX * sumX;
        return denominator == 0 ? 0 : (n * sumXY - sumX * sumY) / denominator;
    }

    // "Facility A > Zone 2 > Grow Bed" -> "Facility A > Zone 2"
    private static string ZoneOf(string location)
    {
        int last = location.LastIndexOf(" > ", StringComparison.Ordinal);
        return last < 0 ? location : location[..last];
    }

    private static DeviceSnapshot? SameZone(DeviceSnapshot device, List<DeviceSnapshot> devices, string category)
    {
        string zone = ZoneOf(device.Location);
        return devices.FirstOrDefault(d =>
            d.Mac != device.Mac &&
            d.Category.Equals(category, StringComparison.OrdinalIgnoreCase) &&
            ZoneOf(d.Location).Equals(zone, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class TriggerOccurrence
    {
        public TriggerOccurrence(DateTime at, string key)
        {
            At = at;
            Key = key;
        }

        public DateTime At { get; }
        public string Key { get; }

        // Actions already counted against this occurrence.
        public HashSet<string> CountedActions { get; } = new(StringComparer.Ordinal);
    }
}

/* Reference List
Agrawal, R., Imielinski, T. and Swami, A., 1993. Mining association rules between sets of items in large databases. In: Proceedings of the 1993 ACM SIGMOD International Conference on Management of Data. New York: ACM, pp. 207-216.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. PriorityQueue<TElement,TPriority> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.priorityqueue-2> [Accessed 19 October 2026].

Montgomery, D.C. and Runger, G.C., 2014. Applied statistics and probability for engineers. 6th ed. Hoboken: Wiley.

Sedgewick, R. and Wayne, K., 2011. Algorithms. 4th ed. Boston: Addison-Wesley.
*/
