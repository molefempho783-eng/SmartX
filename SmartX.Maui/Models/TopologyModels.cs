// Client-side mirrors of the Part 3 topology responses (IIE, 2026).
// Property names match the API's JSON (the serializer ignores letter case),
// so the data fills these classes without any mapping code
// (Microsoft Docs, 2026).

namespace SmartX.Maui.Models;

// One device in the mesh. Status is "Connected", "Down" or "CutOff".
public class TopologyNode
{
    public string Id { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Status { get; set; } = "Connected";
    public int Hops { get; set; }
}

// One radio link between two devices. InTree is true when the
// minimum spanning tree uses it.
public class TopologyLink
{
    public string A { get; set; } = string.Empty;
    public string B { get; set; } = string.Empty;
    public double Cost { get; set; }
    public bool InTree { get; set; }
}

// GET /api/topology
public class TopologySnapshot
{
    public List<TopologyNode> Nodes { get; set; } = new();
    public List<TopologyLink> Links { get; set; } = new();
    public double TreeCost { get; set; }
    public double FullCost { get; set; }
    public int Down { get; set; }
    public int CutOff { get; set; }
}

// GET /api/topology/route/{id}
public class RouteInfo
{
    public string Node { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public List<string> Path { get; set; } = new();
    public double Cost { get; set; }
    public int Hops { get; set; }
    public List<string> NormalPath { get; set; } = new();
    public bool Rerouted { get; set; }
}

// GET /api/topology/traversal?mode=bfs|dfs
public class TraversalInfo
{
    public string Mode { get; set; } = string.Empty;
    public List<string> Order { get; set; } = new();
    public List<string> Down { get; set; } = new();
    public List<string> CutOff { get; set; } = new();
}

// GET /api/topology/mst?algorithm=prim|kruskal
public class MstInfo
{
    public string Algorithm { get; set; } = string.Empty;
    public List<TopologyLink> Links { get; set; } = new();
    public double TotalCost { get; set; }
    public double FullCost { get; set; }
    public double SavedPercent { get; set; }
    public double PrimTotal { get; set; }
    public double KruskalTotal { get; set; }
}

// GET /api/history/range
public class HistoryRangeResult
{
    public List<HistoryPoint> Points { get; set; } = new();
    public int TreeSize { get; set; }
    public int TreeHeight { get; set; }
    public int NodesVisited { get; set; }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. How to serialize and deserialize JSON in .NET. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/how-to> [Accessed ...].
*/