// AVL tree for timestamped telemetry (IIE, 2026).
// Keeps each node's left and right subtree heights within 1 of each other,
// using rotations, so the tree never turns into a list
// (Adelson-Velsky and Landis, 1962; Cormen et al., 2022).

namespace SmartX.Api.Structures;

public sealed class AvlTree
{
    private sealed class Node
    {
        public DateTime Key;
        public double Value;
        public Node? Left, Right;
        public int Height = 1;
        public Node(DateTime key, double value) { Key = key; Value = value; }
    }

    private Node? _root;
    public int Height => HeightOf(_root);

    private static int HeightOf(Node? n) => n == null ? 0 : n.Height;

    private static void UpdateHeight(Node n) =>
        n.Height = 1 + Math.Max(HeightOf(n.Left), HeightOf(n.Right));

    // Balance = left height - right height (Cormen et al., 2022).
    private static int Balance(Node n) => HeightOf(n.Left) - HeightOf(n.Right);

    private static Node RotateRight(Node y)
    {
        Node x = y.Left!;
        y.Left = x.Right;
        x.Right = y;
        UpdateHeight(y);
        UpdateHeight(x);
        return x;
    }

    private static Node RotateLeft(Node x)
    {
        Node y = x.Right!;
        x.Right = y.Left;    // B moves across
        y.Left = x;          // x drops down
        UpdateHeight(x);     // x is lower now, so update it first
        UpdateHeight(y);
        return y;            // y is the new subtree root
    }

    private static Node Rebalance(Node n)
    {
        UpdateHeight(n);
        int balance = Balance(n);

        if (balance > 1)
        {
            if (Balance(n.Left!) < 0) n.Left = RotateLeft(n.Left!);
            return RotateRight(n);
        }
        if (balance < -1)
        {
            if (Balance(n.Right!) > 0) n.Right = RotateRight(n.Right!);
            return RotateLeft(n);
        }
        return n;
    }

    public int NodesVisited;   // how many nodes the last query looked at

    // Range query: only visits subtrees that can overlap the window
    // (Sedgewick and Wayne, 2011).
    public List<(DateTime Time, double Value)> Range(DateTime low, DateTime high)
    {
        var result = new List<(DateTime Time, double Value)>();
        NodesVisited = 0;
        Collect(_root, low, high, result);
        return result;
    }

    private void Collect(Node? n, DateTime low, DateTime high, List<(DateTime Time, double Value)> result)
    {
        if (n == null) return;
        NodesVisited++;

        if (low < n.Key) Collect(n.Left, low, high, result);
        if (low <= n.Key && n.Key <= high) result.Add((n.Key, n.Value));
        if (high > n.Key) Collect(n.Right, low, high, result);
    }


    // Normal BST insert, then rebalance on the way back up (Sedgewick and Wayne, 2011).
    private static Node Insert(Node? n, DateTime key, double value)
    {
        if (n == null) return new Node(key, value);

        if (key < n.Key) n.Left = Insert(n.Left, key, value);
        else if (key > n.Key) n.Right = Insert(n.Right, key, value);
        else n.Value = value;   // same timestamp: overwrite

        return Rebalance(n);
    }

    public int Count;

    public void Add(DateTime key, double value)
    {
        if (!Contains(key)) Count++;      // a repeat timestamp overwrites, so it isn't a new reading
        _root = Insert(_root, key, value);
    }

    public bool Contains(DateTime key)
    {
        Node? n = _root;
        while (n != null)
        {
            if (key < n.Key) n = n.Left;
            else if (key > n.Key) n = n.Right;
            else return true;
        }
        return false;
    }

    // Removes the oldest reading (the leftmost node) to cap memory.
    public void RemoveOldest()
    {
        if (_root == null) return;
        _root = RemoveMin(_root);
        Count--;
    }

    private static Node? RemoveMin(Node n)
    {
        if (n.Left == null) return n.Right;   // this is the smallest: replace it with its right child
        n.Left = RemoveMin(n.Left);
        return Rebalance(n);
    }
}

/* Reference List
Adelson-Velsky, G.M. and Landis, E.M., 1962. An algorithm for the organization of information. Doklady Akademii Nauk SSSR, 146(2), pp. 263-266.

Cormen, T.H., Leiserson, C.E., Rivest, R.L. and Stein, C., 2022. Introduction to Algorithms. 4th ed. Cambridge, MA: MIT Press.

IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Sedgewick, R. and Wayne, K., 2011. Algorithms. 4th ed. Boston: Addison-Wesley.
*/