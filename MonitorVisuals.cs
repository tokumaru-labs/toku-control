using System.Windows;
using System.Windows.Media;
using System.Windows.Input;

namespace TokuControl;

internal sealed class MonitorChart : FrameworkElement
{
    const int Capacity = 60;
    readonly Queue<(double A, double B)> history = new();
    public bool Percent { get; init; }
    public double Scale => Percent ? 100 : Math.Max(1024, history.SelectMany(p => new[] { p.A, p.B }).Where(double.IsFinite).DefaultIfEmpty(0).Max() * 1.12);
    public MonitorChart() { Height = 77; Margin = new Thickness(3, 6, 3, 6); ClipToBounds = true; }
    public void Add(double? a, double? b = null)
    {
        history.Enqueue((a ?? double.NaN, b ?? double.NaN));
        while (history.Count > Capacity) history.Dequeue();
        InvalidateVisual();
    }
    public void Clear() { history.Clear(); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var grid = new Pen(new SolidColorBrush(Color.FromRgb(20, 48, 59)), .6);
        dc.DrawRectangle(Retro.Background, grid, new Rect(0, 0, w, h));
        for (int i = 1; i < 12; i++) dc.DrawLine(grid, new(w * i / 12, 0), new(w * i / 12, h));
        for (int i = 1; i < 4; i++) dc.DrawLine(grid, new(0, h * i / 4), new(w, h * i / 4));
        var points = history.ToArray(); double scale = Scale;
        void Line(bool second, Brush color)
        {
            Point? last = null; var pen = new Pen(color, 1.2);
            for (int i = 0; i < points.Length; i++)
            {
                double value = second ? points[i].B : points[i].A;
                if (!double.IsFinite(value)) { last = null; continue; }
                var point = new Point(w * (Capacity - points.Length + i) / (Capacity - 1), h - Math.Clamp(value / scale, 0, 1) * (h - 3) - 1);
                if (last.HasValue) dc.DrawLine(pen, last.Value, point);
                last = point;
            }
        }
        Line(false, Retro.Green); Line(true, Retro.Cyan);
    }
}

// Procedural globe and decorative circuit diagram. Only explicit peer markers
// represent an estimated network location.
internal sealed class AmbientMonitor(bool globe) : FrameworkElement
{
    IReadOnlyList<GlobePeer> peers = [];
    readonly List<(Point Point, GlobePeer Peer)> hits = [];
    public event Action<GlobePeer>? PeerSelected;
    public void SetPeers(IReadOnlyList<GlobePeer> values) { peers = values; hits.Clear(); InvalidateVisual(); }
    public void FocusLongitude(double longitude) { rotation = -longitude * Math.PI / 180; InvalidateVisual(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var point = e.GetPosition(this);
        foreach (var hit in hits)
            if ((hit.Point - point).Length <= 10) { PeerSelected?.Invoke(hit.Peer); e.Handled = true; return; }
        base.OnMouseLeftButtonDown(e);
    }
    readonly Random random = new(1977);
    readonly List<(Point From, Point To, int Color)> pipes = [];
    readonly HashSet<(int X, int Y)> occupied = [];
    int x = 8, y = 5, color;
    double rotation;
    public long Frames { get; private set; }
    public void Step()
    {
        Frames++; rotation += .009;
        if (!globe && Frames % 2 == 0)
        {
            int cols = Math.Max(8, (int)ActualWidth / 13), rows = Math.Max(5, (int)ActualHeight / 13);
            var choices = new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) }
                .Where(p => p.Item1 >= 0 && p.Item1 < cols && p.Item2 >= 0 && p.Item2 < rows && !occupied.Contains(p)).ToArray();
            if (choices.Length == 0 || x >= cols || y >= rows)
            {
                x = random.Next(cols); y = random.Next(rows); color = (color + 1) % 3;
                if (occupied.Count > cols * rows * .7 || pipes.Count > 700) { occupied.Clear(); pipes.Clear(); }
            }
            else
            {
                var next = choices[random.Next(choices.Length)];
                pipes.Add((new(x * 13 + 6, y * 13 + 6), new(next.Item1 * 13 + 6, next.Item2 * 13 + 6), color));
                occupied.Add((x, y)); (x, y) = next; occupied.Add(next);
            }
        }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.DrawRectangle(Retro.Background, null, new Rect(RenderSize));
        if (globe) DrawGlobe(dc);
        else
        {
            Brush[] colors = [Retro.Green, Retro.Cyan, Retro.Amber];
            foreach (var line in pipes) dc.DrawLine(new Pen(colors[line.Color], 1.5), line.From, line.To);
            dc.DrawRectangle(Retro.Text, null, new Rect(x * 13 + 4, y * 13 + 4, 4, 4));
        }
        dc.Pop();
    }
    void DrawGlobe(DrawingContext dc)
    {
        hits.Clear();
        double r = Math.Min(ActualWidth * .37, ActualHeight * .45);
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var grid = new Pen(new SolidColorBrush(Color.FromRgb(14, 102, 91)), .7);
        var coast = new Pen(Retro.Cyan, 1.3);
        (Point Point, bool Front) Project(double lat, double lon)
        {
            lat *= Math.PI / 180; lon = lon * Math.PI / 180 + rotation;
            double px = Math.Cos(lat) * Math.Sin(lon), z = Math.Cos(lat) * Math.Cos(lon);
            double py = -Math.Sin(lat);
            return (new(center.X + px * r, center.Y + (py * .94 - z * .2) * r), z > 0);
        }
        void Path(IEnumerable<(double Lat, double Lon)> positions, Pen pen)
        {
            (Point Point, bool Front)? last = null;
            foreach (var (lat, lon) in positions)
            {
                var p = Project(lat, lon);
                if (last is { Front: true } old && p.Front) dc.DrawLine(pen, old.Point, p.Point);
                last = p;
            }
        }
        for (int lat = -60; lat <= 60; lat += 20) Path(Enumerable.Range(0, 73).Select(i => ((double)lat, i * 5d)), grid);
        for (int lon = 0; lon < 360; lon += 30) Path(Enumerable.Range(0, 37).Select(i => (-90 + i * 5d, (double)lon)), grid);
        // Deliberately stylized, hand-drawn continent outlines, not map data.
        (double, double)[][] land = [
            [(70,-160),(60,-140),(55,-125),(35,-120),(20,-105),(10,-80),(25,-80),(45,-65),(60,-80),(70,-110),(70,-160)],
            [(10,-80),(8,-55),(-10,-35),(-25,-45),(-55,-70),(-35,-75),(10,-80)],
            [(35,-10),(35,30),(10,50),(-30,30),(-35,18),(0,8),(15,-17),(35,-10)],
            [(36,-10),(60,0),(70,35),(65,100),(55,160),(35,140),(20,110),(8,105),(30,80),(10,75),(30,50),(36,-10)],
            [(-12,115),(-10,140),(-25,153),(-40,145),(-35,115),(-12,115)]
        ];
        foreach (var outline in land) Path(outline, coast);
        dc.DrawEllipse(null, new Pen(Retro.Green, 1), center, r, r);
        foreach (var peer in peers)
        {
            if (peer.Location is not { } location) continue;
            var point = Project(location.Latitude, location.Longitude);
            if (!point.Front) continue;
            Brush color = peer.IsConnection ? Retro.Cyan : peer.Reasons.Contains("4625", StringComparison.Ordinal) ? Retro.Red : Retro.Amber;
            double radius = 2.5 + Math.Min(3, Math.Log2(Math.Max(1, peer.Count)));
            dc.DrawEllipse(null, new Pen(color, .7), point.Point, radius + 3 + Math.Sin(rotation * 3), radius + 3 + Math.Sin(rotation * 3));
            dc.DrawEllipse(color, null, point.Point, radius, radius);
            hits.Add((point.Point, peer));
        }
        dc.DrawLine(grid, new(center.X-r-12, center.Y), new(center.X-r-4, center.Y));
        dc.DrawLine(grid, new(center.X+r+4, center.Y), new(center.X+r+12, center.Y));
    }
}
