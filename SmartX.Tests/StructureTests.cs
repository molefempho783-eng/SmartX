using SmartX.Api.Structures;

// Automated tests for the Part 3 data structures (Microsoft Docs, 2026).
// Each test builds a small case with a known answer and checks the result.

namespace SmartX.Tests;

public class AvlTreeTests
{
    private static readonly DateTime Start = new(2026, 11, 13, 10, 0, 0, DateTimeKind.Utc);

    // One reading per second, so every key is unique and in order.
    private static AvlTree Build(int count)
    {
        var tree = new AvlTree();
        for (int i = 0; i < count; i++)
            tree.Add(Start.AddSeconds(i), i);
        return tree;
    }

    [Fact]
    public void Range_ReturnsOnlyReadingsInsideTheWindow()
    {
        var tree = Build(100);

        var found = tree.Range(Start.AddSeconds(10), Start.AddSeconds(19));

        Assert.Equal(10, found.Count);                       // both ends are included
        Assert.Equal(Start.AddSeconds(10), found[0].Time);
        Assert.Equal(Start.AddSeconds(19), found[^1].Time);
    }

    [Fact]
    public void Tree_StaysBalanced_EvenWhenKeysArriveInOrder()
    {
        // Sorted input would make a plain BST 1000 levels deep.
        var tree = Build(1000);

        Assert.InRange(tree.Height, 10, 14);                 // an AVL tree of 1000 nodes
    }

    [Fact]
    public void Range_VisitsFarFewerNodesThanTheTreeStores()
    {
        var tree = Build(1000);

        var found = tree.Range(Start.AddSeconds(500), Start.AddSeconds(509));

        Assert.Equal(10, found.Count);
        Assert.True(tree.NodesVisited < 40, $"visited {tree.NodesVisited} of 1000");
    }

    [Fact]
    public void Add_WithTheSameTimestamp_OverwritesInsteadOfCounting()
    {
        var tree = new AvlTree();
        tree.Add(Start, 1.0);
        tree.Add(Start, 2.0);

        Assert.Equal(1, tree.Count);
        Assert.Equal(2.0, tree.Range(Start, Start)[0].Value);
    }

    [Fact]
    public void RemoveOldest_DropsTheSmallestTimestamp()
    {
        var tree = Build(3);

        tree.RemoveOldest();

        Assert.Equal(2, tree.Count);
        Assert.False(tree.Contains(Start));
    }

    [Fact]
    public void Range_OnAnEmptyTree_ReturnsNothing()
    {
        var tree = new AvlTree();

        Assert.Empty(tree.Range(DateTime.MinValue, DateTime.MaxValue));
    }
}

public class MeshGraphTests
{
    // Diamond: A-B 1, B-C 2, A-C 4, C-D 3, B-D 6.
    // By hand, the cheapest tree is A-B, B-C, C-D = 6.
    private static MeshGraph Diamond()
    {
        var g = new MeshGraph();
        g.AddEdge("A", "B", 1);
        g.AddEdge("B", "C", 2);
        g.AddEdge("A", "C", 4);
        g.AddEdge("C", "D", 3);
        g.AddEdge("B", "D", 6);
        return g;
    }

    private static bool AllUp(string node) => true;

    [Fact]
    public void Prim_And_Kruskal_GiveTheSameTotal()
    {
        var g = Diamond();

        double prim = g.Prim("A", AllUp).Sum(e => e.Cost);
        double kruskal = g.Kruskal("A", AllUp).Sum(e => e.Cost);

        Assert.Equal(6, prim);
        Assert.Equal(prim, kruskal);
    }

    [Fact]
    public void Prim_And_Kruskal_SkipADownNode()
    {
        var g = Diamond();

        // With C down the only way to D is B-D (6): tree = A-B 1 + B-D 6.
        var prim = g.Prim("A", n => n != "C");
        var kruskal = g.Kruskal("A", n => n != "C");

        Assert.Equal(2, prim.Count);
        Assert.Equal(7, prim.Sum(e => e.Cost));
        Assert.Equal(7, kruskal.Sum(e => e.Cost));
    }

    [Fact]
    public void Bfs_CountsHops()
    {
        var order = Diamond().Bfs("A", AllUp);

        Assert.Equal(4, order.Count);
        Assert.Equal(0, order.First(x => x.Node == "A").Hops);
        Assert.Equal(1, order.First(x => x.Node == "B").Hops);
        Assert.Equal(2, order.First(x => x.Node == "D").Hops);
    }

    [Fact]
    public void Dfs_NeverEntersADownNode()
    {
        var order = Diamond().Dfs("A", n => n != "B");

        Assert.DoesNotContain("B", order);
        Assert.Contains("C", order);
        Assert.Contains("D", order);
    }

    [Fact]
    public void TreePath_RunsFromTheNodeBackToTheRoot()
    {
        var g = Diamond();
        var tree = g.Prim("A", AllUp);

        var path = MeshGraph.TreePath(tree, "A", "D");

        Assert.Equal(new[] { "D", "C", "B", "A" }, path);
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Unit testing C# in .NET using dotnet test and xUnit. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-csharp-with-xunit> [Accessed ...].
*/