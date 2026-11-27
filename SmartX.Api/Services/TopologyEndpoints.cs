using SmartX.Api.Services;

// Part 3 endpoint for the Network Topology page (IIE, 2026).

namespace SmartX.Api.Endpoints;

public static class TopologyEndpoints
{
    public static void MapTopologyEndpoints(this WebApplication app)
    {
        // The whole mesh: nodes with their status, links, and the spanning tree.
        app.MapGet("/api/topology", (TopologyService topology) => Results.Ok(topology.GetTopology()))
            .WithName("Topology")
            .WithTags("Topology")
            .WithSummary("Mesh nodes, links and the minimum spanning tree");

        // Route of one device to the gateway. {id} is a MAC address or GATEWAY.
        app.MapGet("/api/topology/route/{id}", (string id, TopologyService topology) =>
        {
            var route = topology.GetRoute(id);
            return route is null
                ? Results.NotFound(new { error = $"No device matches '{id}'." })
                : Results.Ok(route);
        })
        .WithName("TopologyRoute")
        .WithTags("Topology")
        .WithSummary("Trace one device's path to the gateway by MAC address");

        // BFS or DFS over the devices that are up.
        //   /api/topology/traversal?mode=bfs
        //   /api/topology/traversal?mode=dfs
        app.MapGet("/api/topology/traversal", (TopologyService topology, string? mode) =>
            Results.Ok(topology.Traverse(mode)))
            .WithName("TopologyTraversal")
            .WithTags("Topology")
            .WithSummary("BFS or DFS from the gateway: which devices are reachable, down or cut off");

        // Minimum spanning tree by Prim or Kruskal.
        //   /api/topology/mst?algorithm=prim
        //   /api/topology/mst?algorithm=kruskal
        app.MapGet("/api/topology/mst", (TopologyService topology, string? algorithm) =>
            Results.Ok(topology.GetMst(algorithm)))
            .WithName("TopologyMst")
            .WithTags("Topology")
            .WithSummary("Minimum spanning tree by Prim or Kruskal, with the power saved");
    }


}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.
*/