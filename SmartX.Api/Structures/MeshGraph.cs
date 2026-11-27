// Mesh graph: nodes are ESP32 devices and the gateway, links are the radio
// connections. Stored as an adjacency list, so a node's neighbours are found
// directly (Cormen et al., 2022).

namespace SmartX.Api.Structures;

public record MeshEdge(string A, string B, double Cost)
{
    // The node at the other end of this link.
    public string Other(string node) => node == A ? B : A;
}

public sealed class MeshGraph
{
    private readonly Dictionary<string, List<MeshEdge>> _links = new();
    public List<MeshEdge> Edges = new();

    public void AddNode(string node)
    {
        if (!_links.ContainsKey(node)) _links[node] = new List<MeshEdge>();
    }

    public void AddEdge(string a, string b, double cost)
    {
        AddNode(a);
        AddNode(b);
        var edge = new MeshEdge(a, b, cost);
        Edges.Add(edge);
        _links[a].Add(edge);   // undirected: both ends know about the link
        _links[b].Add(edge);
    }

    // Breadth-first search with a Queue (Cormen et al., 2022).
    // isUp lets the caller say which nodes are working. A node that is
    // down is never entered, so nothing behind it is reached either.
    // The result is in visiting order, with the hop count of each node.
    public List<(string Node, int Hops)> Bfs(string start, Func<string, bool> isUp)
    {
        var result = new List<(string Node, int Hops)>();
        if (!_links.ContainsKey(start) || !isUp(start)) return result;

        var seen = new HashSet<string> { start };
        var queue = new Queue<(string Node, int Hops)>();
        queue.Enqueue((start, 0));

        while (queue.Count > 0)
        {
            var (node, hops) = queue.Dequeue();
            result.Add((node, hops));

            foreach (var edge in _links[node])
            {
                string next = edge.Other(node);
                if (seen.Contains(next) || !isUp(next)) continue;   // seen already, or down
                seen.Add(next);
                queue.Enqueue((next, hops + 1));
            }
        }
        return result;
    }

    // Depth-first search with a Stack (Cormen et al., 2022).
    public List<string> Dfs(string start, Func<string, bool> isUp)
    {
        var result = new List<string>();
        if (!_links.ContainsKey(start) || !isUp(start)) return result;

        var seen = new HashSet<string>();
        var stack = new Stack<string>();
        stack.Push(start);

        while (stack.Count > 0)
        {
            string node = stack.Pop();
            if (seen.Contains(node)) continue;   // it can be pushed twice
            seen.Add(node);
            result.Add(node);

            foreach (var edge in _links[node])
            {
                string next = edge.Other(node);
                if (!seen.Contains(next) && isUp(next))
                    stack.Push(next);
            }
        }
        return result;
    }

    // Prim's minimum spanning tree: grow from the root, always taking the
    // cheapest link to a node not yet in the tree (Cormen et al., 2022).
    // PriorityQueue gives back the smallest cost first (Microsoft Docs, 2026).
    public List<MeshEdge> Prim(string root, Func<string, bool> isUp)
    {
        var chosen = new List<MeshEdge>();
        if (!_links.ContainsKey(root) || !isUp(root)) return chosen;

        var inTree = new HashSet<string> { root };
        var heap = new PriorityQueue<(MeshEdge Edge, string To), double>();

        // Put every usable link of this node on the heap.
        void AddLinks(string node)
        {
            foreach (var edge in _links[node])
            {
                string other = edge.Other(node);
                if (!inTree.Contains(other) && isUp(other))
                    heap.Enqueue((edge, other), edge.Cost);
            }
        }

        AddLinks(root);

        while (heap.Count > 0)
        {
            var (edge, to) = heap.Dequeue();      // cheapest link first
            if (inTree.Contains(to)) continue;    // that node is already in: this link would make a loop

            inTree.Add(to);
            chosen.Add(edge);
            AddLinks(to);
        }
        return chosen;
    }

    // Kruskal's minimum spanning tree: take links cheapest first, skipping any
    // link that would join two nodes that are already connected
    // (Cormen et al., 2022). Only nodes reachable from the root are used, so
    // the result matches Prim even when some nodes are down.
    public List<MeshEdge> Kruskal(string root, Func<string, bool> isUp)
    {
        var chosen = new List<MeshEdge>();
        var reachable = Bfs(root, isUp).Select(x => x.Node).ToHashSet();

        // Union-find: every node starts as the leader of its own group.
        var leader = new Dictionary<string, string>();
        foreach (var node in reachable) leader[node] = node;

        string Find(string x)
        {
            while (leader[x] != x)
            {
                leader[x] = leader[leader[x]];   // shortcut so later lookups are faster
                x = leader[x];
            }
            return x;
        }

        var links = Edges
            .Where(e => reachable.Contains(e.A) && reachable.Contains(e.B))
            .OrderBy(e => e.Cost);

        foreach (var edge in links)
        {
            string a = Find(edge.A);
            string b = Find(edge.B);
            if (a == b) continue;   // already connected: this link would make a loop

            leader[a] = b;          // join the two groups
            chosen.Add(edge);
        }
        return chosen;
    }

    // The route from a node to the root, following only the links in a
    // spanning tree. Node first, root last. Null if the node isn't in the tree.
    public static List<string>? TreePath(List<MeshEdge> tree, string root, string node)
    {
        // Walk out from the root and remember who each node was reached from.
        var parent = new Dictionary<string, string?> { [root] = null };
        var queue = new Queue<string>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            foreach (var edge in tree.Where(e => e.A == current || e.B == current))
            {
                string next = edge.Other(current);
                if (parent.ContainsKey(next)) continue;
                parent[next] = current;
                queue.Enqueue(next);
            }
        }

        if (!parent.ContainsKey(node)) return null;   // not connected to the root

        // Follow the parents back up to the root.
        var path = new List<string>();
        for (string? n = node; n != null; n = parent[n])
            path.Add(n);
        return path;
    }
}

/* Reference List
Cormen, T.H., Leiserson, C.E., Rivest, R.L. and Stein, C., 2022. Introduction to Algorithms. 4th ed. Cambridge, MA: MIT Press.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. PriorityQueue<TElement,TPriority> class. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.priorityqueue-2> [Accessed 19 October 2026].
*/