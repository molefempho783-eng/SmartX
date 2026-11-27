using SmartX.Maui.Models;

// Draws the mesh network with Microsoft.Maui.Graphics, the same way
// TimelineDrawable draws the telemetry chart (Microsoft Docs, 2026).
// Layout: the gateway on the left, then one column per zone.

namespace SmartX.Maui.Charts;

public class TopologyDrawable : IDrawable
{
    // Set by the page before it asks the GraphicsView to redraw.
    public TopologySnapshot? Snapshot { get; set; }

    // Node ids from the selected device to the gateway (empty = none).
    public List<string> HighlightPath { get; set; } = new();

    private static readonly Color Background = Color.FromArgb("#1e1e1e");
    private static readonly Color PlainLink = Color.FromArgb("#4b5563");
    private static readonly Color TreeLink = Color.FromArgb("#22c55e");
    private static readonly Color PathLink = Color.FromArgb("#fbbf24");
    private static readonly Color Muted = Color.FromArgb("#9ca3af");

    public void Draw(ICanvas canvas, RectF rect)
    {
        canvas.FillColor = Background;
        canvas.FillRoundedRectangle(rect, 6);

        if (Snapshot is null || Snapshot.Nodes.Count == 0)
        {
            canvas.FontSize = 12;
            canvas.FontColor = Muted;
            canvas.DrawString("Waiting for the mesh...", rect.X, rect.Y, rect.Width, rect.Height,
                Microsoft.Maui.Graphics.HorizontalAlignment.Center,
                Microsoft.Maui.Graphics.VerticalAlignment.Center);
            return;
        }

        var positions = Layout(Snapshot.Nodes, rect);

        // 1. Links first, so the nodes are drawn on top of them.
        foreach (var link in Snapshot.Links)
        {
            if (!positions.TryGetValue(link.A, out var a) || !positions.TryGetValue(link.B, out var b))
                continue;

            canvas.StrokeColor = link.InTree ? TreeLink : PlainLink;
            canvas.StrokeSize = link.InTree ? 3 : 1;
            canvas.DrawLine(a, b);
        }

        // 2. The selected route, drawn over the links.
        canvas.StrokeColor = PathLink;
        canvas.StrokeSize = 5;
        for (int i = 0; i < HighlightPath.Count - 1; i++)
        {
            if (positions.TryGetValue(HighlightPath[i], out var a) &&
                positions.TryGetValue(HighlightPath[i + 1], out var b))
                canvas.DrawLine(a, b);
        }

        // 3. Nodes and their short labels.
        canvas.FontSize = 10;
        canvas.FontColor = Colors.White;
        foreach (var node in Snapshot.Nodes)
        {
            var p = positions[node.Id];
            canvas.FillColor = StatusColor(node.Status);
            canvas.FillCircle(p, 11);
            canvas.StrokeColor = Colors.White;
            canvas.StrokeSize = 1;
            canvas.DrawCircle(p, 11);

            canvas.DrawString(ShortName(node.Id), p.X - 24, p.Y + 13, 48, 14,
                Microsoft.Maui.Graphics.HorizontalAlignment.Center,
                Microsoft.Maui.Graphics.VerticalAlignment.Top);
        }
    }

    // Gateway on the left, then one column per zone. Each column spaces its
    // devices evenly from top to bottom.
    private static Dictionary<string, PointF> Layout(List<TopologyNode> nodes, RectF rect)
    {
        var positions = new Dictionary<string, PointF>();

        var zones = nodes
            .Where(n => n.Id != "GATEWAY")
            .GroupBy(n => ZoneOf(n.Id))
            .OrderBy(g => g.Key)
            .ToList();

        float left = rect.Left + 40;
        float columnGap = (rect.Width - 80) / Math.Max(1, zones.Count);

        positions["GATEWAY"] = new PointF(left, rect.Center.Y);

        for (int z = 0; z < zones.Count; z++)
        {
            var members = zones[z].OrderBy(n => n.Id).ToList();
            float x = left + columnGap * (z + 1);
            float rowGap = (rect.Height - 50) / members.Count;

            for (int i = 0; i < members.Count; i++)
                positions[members[i].Id] = new PointF(x, rect.Top + 20 + rowGap * (i + 0.5f));
        }

        return positions;
    }

    // Zone = 4th part of the MAC, like the backend (24:6F:28:01:00:02 -> "01").
    private static string ZoneOf(string id)
    {
        var parts = id.Split(':');
        return parts.Length > 3 ? parts[3] : "?";
    }

    // Short label so the map stays readable: "01:02" = zone 01, device 02.
    public static string ShortName(string id)
    {
        if (id == "GATEWAY") return "GW";
        var parts = id.Split(':');
        return parts.Length >= 6 ? $"{parts[3]}:{parts[5]}" : id;
    }

    private static Color StatusColor(string status) => status switch
    {
        "Down" => Color.FromArgb("#dc2626"),
        "CutOff" => Color.FromArgb("#f97316"),
        _ => Color.FromArgb("#16a34a")
    };
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Graphics in .NET MAUI. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/maui/user-interface/graphics/> [Accessed ...].
*/