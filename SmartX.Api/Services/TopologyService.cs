using SmartX.Api.Models;
using SmartX.Api.Structures;
using System.Runtime;


// Builds the mesh graph from the registered devices and works out which
// devices are connected, down or cut off, and the cheapest routing tree
// (IIE, 2026; Cormen et al., 2022).

namespace SmartX.Api.Services;

public sealed class TopologyService
{
    public const string Gateway = "GATEWAY";

    private readonly DeviceRegistry _registry;
    private readonly AlertTracker _alerts;

    public TopologyService(DeviceRegistry registry, AlertTracker alerts)
    {
        _registry = registry;
        _alerts = alerts;
    }

    public TopologySnapshot GetTopology()
    {
        var disconnected = _alerts.GetDisconnected();
        var devices = _registry.All(disconnected);
        var graph = BuildMesh(devices);

        // A node is up unless the watchdog says it stopped reporting.
        Func<string, bool> isUp = node => node == Gateway || !disconnected.Contains(node);

        var reached = graph.Bfs(Gateway, isUp).ToDictionary(x => x.Node, x => x.Hops);
        var tree = graph.Prim(Gateway, isUp);
        var inTree = tree.ToHashSet();

        var nodes = new List<TopologyNode> { new(Gateway, "Central server", "Gateway", "Connected", 0) };
        foreach (var d in devices)
        {
            string status = disconnected.Contains(d.Mac) ? "Down"
                          : reached.ContainsKey(d.Mac) ? "Connected"
                          : "CutOff";
            nodes.Add(new TopologyNode(d.Mac, d.Location, d.Category, status,
                                       reached.TryGetValue(d.Mac, out int hops) ? hops : -1));
        }

        var links = graph.Edges
            .Select(e => new TopologyLink(e.A, e.B, e.Cost, inTree.Contains(e)))
            .ToList();

        return new TopologySnapshot(
            nodes,
            links,
            tree.Sum(e => e.Cost),
            graph.Edges.Sum(e => e.Cost),
            nodes.Count(n => n.Status == "Down"),
            nodes.Count(n => n.Status == "CutOff"));
    }

    public RouteInfo? GetRoute(string id)
    {
        var disconnected = _alerts.GetDisconnected();
        var devices = _registry.All(disconnected);
        var graph = BuildMesh(devices);

        string mac = id.Equals(Gateway, StringComparison.OrdinalIgnoreCase) ? Gateway : MacKey.Normalize(id);
        if (mac != Gateway && !devices.Any(d => d.Mac == mac)) return null;   // unknown device

        if (disconnected.Contains(mac))
            return new RouteInfo(mac, "Down", new List<string>(), 0, 0, new List<string>(), false);

        Func<string, bool> isUp = node => node == Gateway || !disconnected.Contains(node);

        var tree = graph.Prim(Gateway, isUp);              // the tree right now
        var healthy = graph.Prim(Gateway, _ => true);      // the tree if nothing had failed

        var path = MeshGraph.TreePath(tree, Gateway, mac);
        var normal = MeshGraph.TreePath(healthy, Gateway, mac) ?? new List<string>();

        if (path == null)
            return new RouteInfo(mac, "CutOff", new List<string>(), 0, 0, normal, true);

        // Add up the cost of each hop along the path.
        double cost = 0;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            string a = path[i], b = path[i + 1];
            cost += tree.First(e => (e.A == a && e.B == b) || (e.A == b && e.B == a)).Cost;
        }

        bool rerouted = !path.SequenceEqual(normal);
        return new RouteInfo(mac, "Connected", path, cost, path.Count - 1, normal, rerouted);
    }

    // BFS or DFS from the gateway over the devices that are up.
    // Devices it can't reach are either down or cut off.
    public TraversalInfo Traverse(string? mode)
    {
        var disconnected = _alerts.GetDisconnected();
        var devices = _registry.All(disconnected);
        var graph = BuildMesh(devices);
        Func<string, bool> isUp = node => node == Gateway || !disconnected.Contains(node);

        bool dfs = string.Equals(mode, "dfs", StringComparison.OrdinalIgnoreCase);
        List<string> order = dfs
            ? graph.Dfs(Gateway, isUp)
            : graph.Bfs(Gateway, isUp).Select(x => x.Node).ToList();

        var down = devices.Where(d => disconnected.Contains(d.Mac)).Select(d => d.Mac).ToList();
        var cutOff = devices
            .Where(d => !disconnected.Contains(d.Mac) && !order.Contains(d.Mac))
            .Select(d => d.Mac)
            .ToList();

        return new TraversalInfo(dfs ? "DFS" : "BFS", order, down, cutOff);
    }

    // The minimum spanning tree by Prim or Kruskal. Both are run, so the
    // two totals can be compared.
    public MstInfo GetMst(string? algorithm)
    {
        var disconnected = _alerts.GetDisconnected();
        var devices = _registry.All(disconnected);
        var graph = BuildMesh(devices);
        Func<string, bool> isUp = node => node == Gateway || !disconnected.Contains(node);

        var prim = graph.Prim(Gateway, isUp);
        var kruskal = graph.Kruskal(Gateway, isUp);

        bool useKruskal = string.Equals(algorithm, "kruskal", StringComparison.OrdinalIgnoreCase);
        var chosen = useKruskal ? kruskal : prim;

        double total = chosen.Sum(e => e.Cost);
        double full = graph.Edges.Sum(e => e.Cost);
        double saved = full == 0 ? 0 : Math.Round((full - total) / full * 100, 1);

        return new MstInfo(
            useKruskal ? "Kruskal" : "Prim",
            chosen.Select(e => new TopologyLink(e.A, e.B, e.Cost, true)).ToList(),
            total,
            full,
            saved,
            prim.Sum(e => e.Cost),
            kruskal.Sum(e => e.Cost));
    }

    private static MeshGraph BuildMesh(List<DeviceSnapshot> devices)
    {
        var graph = new MeshGraph();
        graph.AddNode(Gateway);

        // Group the devices by zone, in a fixed order.
        var zones = devices
            .GroupBy(d => ZoneOf(d.Mac))
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.OrderBy(d => d.Mac, StringComparer.Ordinal).ToList())
            .ToList();

        if (zones.Count == 0) return graph;

        // Inside a zone: every device linked to every other device.
        foreach (var zone in zones)
            for (int i = 0; i < zone.Count; i++)
                for (int j = i + 1; j < zone.Count; j++)
                    graph.AddEdge(zone[i].Mac, zone[j].Mac, Cost(zone[i].Mac, zone[j].Mac, 2.0));

        // Between zones: each device to the same-category device next door.
        for (int z = 1; z < zones.Count; z++)
            foreach (var device in zones[z])
            {
                var partner = zones[z - 1].FirstOrDefault(d => d.Category == device.Category);
                if (partner != null)
                    graph.AddEdge(partner.Mac, device.Mac, Cost(partner.Mac, device.Mac, 5.0));
            }

        // Gateway: linked to the first and last zone's router.
        string first = RouterOf(zones[0]);
        string last = RouterOf(zones[^1]);
        graph.AddEdge(Gateway, first, Cost(Gateway, first, 3.0));
        if (last != first)
            graph.AddEdge(Gateway, last, Cost(Gateway, last, 7.0));

        return graph;
    }

    // A zone's router is its power meter, or its first device if it has none.
    private static string RouterOf(List<DeviceSnapshot> zone) =>
        (zone.FirstOrDefault(d => d.Category == "Power Consumption") ?? zone[0]).Mac;

    // Simulator MACs look like 24:6F:28:<zone>:00:<device>.
    private static string ZoneOf(string mac)
    {
        var parts = mac.Split(':');
        return parts.Length >= 6 ? parts[3] : "00";
    }

    // Link cost: a base value plus a little from the two MACs. The same two
    // MACs always give the same cost, so results are repeatable.
    private static double Cost(string a, string b, double baseCost)
    {
        int sum = a.Sum(c => (int)c) + b.Sum(c => (int)c);
        return baseCost + (sum % 8) * 0.25;
    }
}

public record TopologyNode(string Id, string Location, string Category, string Status, int Hops);

public record TopologyLink(string A, string B, double Cost, bool InTree);

public record TopologySnapshot(
    List<TopologyNode> Nodes,
    List<TopologyLink> Links,
    double TreeCost,
    double FullCost,
    int Down,
    int CutOff);

public record RouteInfo(string Node, string Status, List<string> Path, double Cost, int Hops,
                        List<string> NormalPath, bool Rerouted);

public record TraversalInfo(string Mode, List<string> Order, List<string> Down, List<string> CutOff);

public record MstInfo(string Algorithm, List<TopologyLink> Links, double TotalCost, double FullCost,
                      double SavedPercent, double PrimTotal, double KruskalTotal);


/* Reference List
Cormen, T.H., Leiserson, C.E., Rivest, R.L. and Stein, C., 2022. Introduction to Algorithms. 4th ed. Cambridge, MA: MIT Press.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/