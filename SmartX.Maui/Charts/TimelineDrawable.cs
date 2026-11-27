using SmartX.Maui.Models;

// Timeline chart for the selected device, drawn with Microsoft.Maui.Graphics.
// The points arrive from the API already sorted by timestamp (the
// SortedDictionary does the ordering), so the chart just draws them left to
// right (Microsoft Docs, 2026; IIE, 2026).

namespace SmartX.Maui.Charts;

public class TimelineDrawable : IDrawable
{
    public IReadOnlyList<HistoryPoint> Points { get; set; } = Array.Empty<HistoryPoint>();
    public double? LowThreshold { get; set; }
    public double? HighThreshold { get; set; }
    public string Unit { get; set; } = string.Empty;

    private static readonly Color Background = Color.FromArgb("#1e1e1e");
    private static readonly Color Line = Color.FromArgb("#60a5fa");
    private static readonly Color Alarm = Color.FromArgb("#ef4444");
    private static readonly Color Muted = Color.FromArgb("#7d8590");

    public void Draw(ICanvas canvas, RectF rect)
    {
        canvas.FillColor = Background;
        canvas.FillRoundedRectangle(rect, 6);

        canvas.FontSize = 11;
        canvas.FontColor = Muted;

        if (Points.Count < 2)
        {
            canvas.DrawString("Waiting for readings...", rect.X, rect.Y, rect.Width, rect.Height,
                Microsoft.Maui.Graphics.HorizontalAlignment.Center, Microsoft.Maui.Graphics.VerticalAlignment.Center);
            return;
        }

        var plot = new RectF(rect.X + 44, rect.Y + 12, rect.Width - 56, rect.Height - 34);

        double min = Points.Min(p => p.Value);
        double max = Points.Max(p => p.Value);
        if (LowThreshold is double low) min = Math.Min(min, low);
        if (HighThreshold is double high) max = Math.Max(max, high);
        if (max - min < 1) { max += 0.5; min -= 0.5; }
        double pad = (max - min) * 0.08;
        min -= pad;
        max += pad;

        DateTime t0 = Points[0].Timestamp;
        double span = Math.Max(1, (Points[Points.Count - 1].Timestamp - t0).TotalSeconds);

        float X(DateTime t) => plot.Left + (float)((t - t0).TotalSeconds / span) * plot.Width;
        float Y(double v) => plot.Bottom - (float)((v - min) / (max - min)) * plot.Height;

        // Axis labels.
        canvas.DrawString($"{max:0.#}{Unit}", rect.X + 2, plot.Top - 6, 40, 14,
            Microsoft.Maui.Graphics.HorizontalAlignment.Right, Microsoft.Maui.Graphics.VerticalAlignment.Center);
        canvas.DrawString($"{min:0.#}{Unit}", rect.X + 2, plot.Bottom - 8, 40, 14,
            Microsoft.Maui.Graphics.HorizontalAlignment.Right, Microsoft.Maui.Graphics.VerticalAlignment.Center);
        canvas.DrawString(Points[0].Timestamp.ToLocalTime().ToString("HH:mm:ss"), plot.Left, plot.Bottom + 4, 80, 14,
            Microsoft.Maui.Graphics.HorizontalAlignment.Left, Microsoft.Maui.Graphics.VerticalAlignment.Top);
        canvas.DrawString(Points[Points.Count - 1].Timestamp.ToLocalTime().ToString("HH:mm:ss"), plot.Right - 80, plot.Bottom + 4, 80, 14,
            Microsoft.Maui.Graphics.HorizontalAlignment.Right, Microsoft.Maui.Graphics.VerticalAlignment.Top);

        // Threshold lines (dashed).
        canvas.StrokeColor = Alarm;
        canvas.StrokeSize = 1;
        canvas.StrokeDashPattern = new float[] { 4, 4 };
        if (LowThreshold is double lo) canvas.DrawLine(plot.Left, Y(lo), plot.Right, Y(lo));
        if (HighThreshold is double hi) canvas.DrawLine(plot.Left, Y(hi), plot.Right, Y(hi));
        canvas.StrokeDashPattern = null;

        // The reading line.
        var path = new PathF();
        path.MoveTo(X(Points[0].Timestamp), Y(Points[0].Value));
        for (int i = 1; i < Points.Count; i++)
            path.LineTo(X(Points[i].Timestamp), Y(Points[i].Value));

        canvas.StrokeColor = Line;
        canvas.StrokeSize = 2;
        canvas.DrawPath(path);

        // Mark out-of-range readings in red.
        canvas.FillColor = Alarm;
        foreach (var p in Points)
        {
            bool outOfRange = (LowThreshold is double l && p.Value < l) || (HighThreshold is double h && p.Value > h);
            if (outOfRange)
                canvas.FillCircle(X(p.Timestamp), Y(p.Value), 3);
        }
    }
}

/* Reference List
IIE, 2026. PROG7312 POE. The Independent Institute of Education (Pty) Ltd.

Microsoft Docs, 2026. Graphics in .NET MAUI. [online] Available at: <https://learn.microsoft.com/en-us/dotnet/maui/user-interface/graphics/> [Accessed 19 October 2026].
*/
