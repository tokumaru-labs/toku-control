using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TokuControl;

// Paint each building as its own visual. WPF hit-tests the same geometry that
// it draws, including roofs and roads (not an overlapping rectangular bitmap).
internal sealed partial class DiskMap(bool radar, Action<DiskItem> open) : Canvas
{
    static readonly Brush[] colors = new[]{"#32EAF9", "#BC79FF", "#5AF492", "#FF6FB5", "#FFC252", "#598FFF"}.Select(Retro.Brush).ToArray();
    static readonly Brush ink = Retro.Brush("#020724"), grid = Retro.Brush("#0D2954"),
        black = Retro.Brush("#010716"), sky = Retro.Brush("#A5F6FF"), lamp = Retro.Brush("#FFE582"),
        water = Retro.Brush("#031713"), trace = Retro.Brush("#176A4C"), beam = Retro.Brush("#47FFA6");
    static readonly Typeface font = new("Lucida Console, MS Gothic");
    public static Brush ColorFor(int index) => colors[index % colors.Length];

    const int ChildLimit = 6;
    readonly Canvas lights = new() { IsHitTestVisible = false };
    readonly Reticle marker = new() { IsHitTestVisible = false, Width = 30, Height = 30 };
    readonly RotateTransform rotation = new(0, C, C);
    bool running;
    internal bool Moving => running;
    readonly TextBlock center = new()
    {
        Width = 96, TextAlignment = TextAlignment.Center, Foreground = beam, FontSize = 19, IsHitTestVisible = false
    };
    internal Action<DiskItem,Point?>? Context { get; set; }
    internal Action<DiskItem?>? Inspect { get; set; }

    public void Motion(bool enabled)
    {
        if (!enabled) EndGrowth();
        bool run = enabled && (lights.Children.Count > 0 || route != null);
        if (run == running) return;
        running = run;
        MoveTraffic(run);
        // One composited layer per map. No timers, repeated scans or per-frame tower redraws.
        if (radar)
        {
            var sweep = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(10)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(sweep, 12);
            rotation.BeginAnimation(RotateTransform.AngleProperty, run ? sweep : null);
            lights.Visibility = run ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            var blink = new DoubleAnimation(.12, 1, TimeSpan.FromSeconds(1.35))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(blink, 8);
            lights.BeginAnimation(OpacityProperty, run ? blink : null);
        }
    }

    internal static string Share(long bytes, long total)
    {
        if (total <= 0) return "—";
        double value = bytes * 100d / total;
        return value is > 0 and < .1 ? "<0.1%" : $"{value:0.0}%";
    }

    internal sealed class Glyph : FrameworkElement
    {
        public required DiskItem Item { get; init; }
        public required Point Probe { get; init; }
        public required bool Selected { get; init; }
        public required Action<DrawingContext> Paint { get; init; }
        internal Predicate<Point>? Contains { get; init; }
        public int TowerHeight { get; init; }
        protected override void OnRender(DrawingContext dc) => Paint(dc);
        protected override HitTestResult? HitTestCore(PointHitTestParameters args) =>
            Contains == null ? base.HitTestCore(args) :
            Contains(args.HitPoint) ? new PointHitTestResult(this,args.HitPoint) : null;
    }

    internal void Highlight(DiskItem? item, DiskItem selected)
    {
        var focus = item ?? selected;
        if (radar) center.Text = Share(focus.Bytes, (focus.Parent ?? focus).Bytes);
        var target = item == null ? null : Children.OfType<Glyph>().FirstOrDefault(g => g.Item == item);
        marker.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
        if (target == null) return;
        SetLeft(marker, target.Probe.X - 15);
        SetTop(marker, target.Probe.Y - 15);
    }

    sealed class Reticle : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            foreach (int sx in new[] { -1, 1 })
            foreach (int sy in new[] { -1, 1 })
            {
                var corner = new Point(15+sx*12,15+sy*12);
                foreach (var (color, w) in new[] { (black, 5), (Brushes.White, 2) })
                {
                    Line(dc,color,corner,new(15+sx*4,corner.Y),w);
                    Line(dc,color,corner,new(corner.X,15+sy*4),w);
                }
            }
        }
    }

    void Bind(FrameworkElement control, DiskItem item, int annex = -1)
    {
        string detail = $"#{item.Rank:00}   {item.Size}   {Share(item.Bytes, item.Parent!.Bytes)}";
        control.Cursor = Cursors.Hand;
        control.ToolTip = item.FullPath + "\n" + detail + UiLang.T("   /   親フォルダー内", "   /   within parent");
        ToolTipService.SetInitialShowDelay(control, 220);
        if (!radar && Scenery != CityScene.Towers)
            control.ToolTip += "\n" + BuildingHint(item,annex);
        AutomationProperties.SetName(control, item.Name + " " + detail + (radar ? "" : " " + item.Building.VenueAt(annex)));
        control.MouseRightButtonDown += (_,_)=>Context?.Invoke(item,null);
        control.MouseRightButtonUp += (_,e) =>
        { e.Handled=true; Context?.Invoke(item,control.PointToScreen(e.GetPosition(control))); };
        control.MouseEnter += (_, _) => Inspect?.Invoke(item);
        control.MouseLeave += (_, _) => Inspect?.Invoke(null);
        control.MouseLeftButtonDown += (_, e) => { e.Handled = true; open(item); };
    }

    void Add(DiskItem item, Point probe, bool selected, Action<DrawingContext> paint, int height = 0,
        Predicate<Point>? contains = null, int annex = -1)
    {
        var glyph = new Glyph
        {
            Width = Width, Height = Height, Item = item, Probe = probe, Selected = selected, Paint = paint,
            TowerHeight = height, Contains = contains
        };
        Bind(glyph, item, annex);
        Children.Add(glyph);
    }

    static SolidColorBrush Tone(Brush brush, double intensity)
    {
        var c = ((SolidColorBrush)brush).Color;
        var b = new SolidColorBrush(Color.FromRgb((byte)(c.R * intensity), (byte)(c.G * intensity), (byte)(c.B * intensity)));
        b.Freeze(); return b;
    }
    static void Box(DrawingContext dc, Brush color, double x, double y, double w, double h) =>
        dc.DrawRectangle(color, null, new Rect(x, y, w, h));
    static void Line(DrawingContext dc, Brush color, Point a, Point b, double w = 1) => dc.DrawLine(new Pen(color, w), a, b);
    static void Polygon(DrawingContext dc, Brush color, Pen? pen, params Point[] points)
    {
        var path = new StreamGeometry();
        using (var c = path.Open())
        {
            c.BeginFigure(points[0], true, true);
            for (int i = 1; i < points.Length; i++) c.LineTo(points[i], true, false);
        }
        path.Freeze(); dc.DrawGeometry(color, pen, path);
    }
    static void Text(DrawingContext dc, string text, Brush color, int px, double x, double y, double width)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, font, px, color, 1)
        {
            TextAlignment = TextAlignment.Center, MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
        };
        dc.DrawText(ft, new Point(x - width / 2, y - ft.Height / 2));
    }
    const int C = 160;
    static Point Dial(double turn, double radius) =>
        new(C + radius * Math.Sin(turn * 2 * Math.PI), C - radius * Math.Cos(turn * 2 * Math.PI));

    protected override void OnRender(DrawingContext dc)
    {
        Box(dc, radar ? water : ink, 0, 0, Width, Height);
        if (!radar)
        {
            if (Scenery != CityScene.Towers && Backdrop != null)
            {
                dc.DrawImage(Backdrop,new Rect(0,0,Width,Height));
                if (GrowingCity) DrawResidences(dc);
                dc.DrawRectangle(Scenery==CityScene.Night ? nightShade : dayShade,null,new Rect(0,0,Width,Height));
                return;
            }
            for (int y = -320; y < 800; y += 32)
            {
                Line(dc, grid, new(0,y), new(624,y+312));
                Line(dc, grid, new(0,y), new(624,y-312));
            }
            return;
        }
        for (int i = 0; i < 320; i += 20)
        {
            Line(dc, Tone(trace,.4), new(i,0), new(i,320));
            Line(dc, Tone(trace,.4), new(0,i), new(320,i));
        }
        for (int r = 50; r <= 150; r += 25) dc.DrawEllipse(null, new Pen(trace, 1), new Point(C,C), r, r);
        for (int i = 0; i < 120; i++) Line(dc, i % 5 == 0 ? beam : trace, Dial(i / 120d,145), Dial(i / 120d,i % 5 == 0 ? 156 : 150));
    }

    public void Draw(DiskItem[] items, DiskItem current, DiskItem area)
    {
        Motion(false);
        route=null;
        Width = radar ? 320 : 624; Height = radar ? 320 : 496;
        ClipToBounds = true;
        Children.Clear();
        lights.Children.Clear();
        lights.Width = Width; lights.Height = Height;
        if (radar) DrawRadar(items, current, area);
        else
        {
            Development = Displayed = CityGrowth.For(area.Files, area.Bytes);
            Backdrop = Scenery == CityScene.Towers ? null : Art!.Landscape(Scenery,GrowingCity);
            if (Backdrop != null) DrawDistricts(items,current,area);
            else DrawCity(items,current,area);
            InvalidateVisual();
        }
        Children.Add(lights);
        marker.Visibility = Visibility.Collapsed;
        Children.Add(marker);
    }

    void DrawRadar(DiskItem[] items, DiskItem current, DiskItem area)
    {
        // Both radii use the same denominator. Gaps in the outer band represent
        // loose files and further subfolders; they still belong to this directory.
        double cursor = 0;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            if (item.Bytes == 0) continue;
            int index = i, rank = item.Rank;
            bool selected = item == current;
            double start = cursor, end = cursor += (double)item.Bytes / area.Bytes;
            var fill = selected ? ColorFor(i) : Tone(beam, .94 - i * .078);
            double split = start;
            var parts = item.Directories.Take(ChildLimit).Where(d => d.Bytes > 0).ToArray();
            double remainder = start + parts.Sum(d => d.Bytes) / (double)area.Bytes;
            Add(item, Dial((start + end) * .5, 79), selected, dc =>
            {
                Band(dc, start, end, 51, 105, fill);
                Band(dc, remainder, end, 105, 140, Tone(fill, .46));
                if (end - start > .054)
                {
                    var at = Dial((start + end) * .5, 79);
                    Text(dc, rank.ToString("D2"), black, 14, at.X, at.Y, 44);
                }
                if (selected) Band(dc, start, end, 140, 145, Brushes.White);
                else Band(dc, start, end, 140, 144, ColorFor(index));
            });
            for (int j = 0; j < parts.Length; j++)
            {
                DiskItem child = parts[j];
                double a = split, b = split += (double)child.Bytes / area.Bytes;
                var sub = Tone(ColorFor(index), j % 2 == 0 ? .93 : .64);
                Add(child, Dial((a + b) * .5, 123), false, dc => Band(dc, a, b, 105, 140, sub));
            }
        }
        if (cursor > 0)
        {
            lights.Visibility = Visibility.Collapsed;
            lights.RenderTransform = rotation;
            for (int i = 0; i < 6; i++)
            {
                var a = Dial(-i * .008, 49);
                var b = Dial(-i * .008, 150);
                lights.Children.Add(new System.Windows.Shapes.Line {
                    X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = Brushes.White,
                    StrokeThickness = i == 0 ? 1.8 : 4, Opacity = i == 0 ? .88 : .22 - i * .035
                });
            }
        }
        SetLeft(center, 112); SetTop(center, 150); Children.Add(center);
    }

    static void Band(DrawingContext dc, double a, double b, int r, int outer, Brush color)
    {
        if (b <= a) return;
        int count = (int)Math.Ceiling((b-a)*180);
        var points = new Point[(count+1)*2];
        for (int j=0; j<=count; j++)
        {
            double t = a+(b-a)*j/count;
            points[j] = Dial(t,outer); points[points.Length-1-j] = Dial(t,r);
        }
        Polygon(dc,color,new Pen(water,Math.Min(1.2,(b-a)*220)),points);
    }

    void DrawCity(DiskItem[] items, DiskItem current, DiskItem area)
    {
        if (items.Length == 0) return;
        // Keep the same scale across pages and across both levels. A single
        // screen column per footprint keeps every visible roof independently hittable.
        long max = Math.Max(1, area.Directories[0].Bytes);
        for (int i = 0; i < items.Length; i++)
        {
            int row = i / 3, count = Math.Min(3, items.Length - row * 3);
            int x = 312 + (2 * (i % 3) - count + 1) * 102;
            int y = (items.Length > 3 ? 162 + row * 246 : 285);
            var item = items[i];
            int rank = item.Rank;
            bool selected = item == current;
            var color = ColorFor(i);
            var pad = new Pad { Width = Width, Height = Height, Paint = dc => Base(dc, x, y, color, selected) };
            Bind(pad, item);
            Children.Add(pad);
            void Tower(DiskItem node, int order, int dx, int dy, int width)
            {
                int h = 18 + (int)Math.Round(102 * Math.Sqrt((double)node.Bytes / max));
                int cx = x + dx, cy = y + dy;
                bool main = node == item;
                bool mast = main || order == 1;
                var face = main ? color : Tone(color, order % 2 == 0 ? .85 : .98);
                Add(node, new Point(cx, cy - h), node == current,
                    dc => Building(dc, cx, cy, width, h, face, mast, node == current), h);
                if (mast)
                {
                    var light = new Border { Background = main ? Retro.Red : lamp, Width = 5, Height = 5 };
                    SetLeft(light, cx-2); SetTop(light, cy-h-width/2-13);
                    lights.Children.Add(light);
                }
            }
            int n = Math.Min(ChildLimit, item.Directories.Length);
            Tower(item, rank, 0, -7, n <= 4 ? 24 : 18);
            for (int j = 0; j < n; j++)
            {
                int level = j / 2;
                int dx = n <= 2 ? 52 : n <= 4 ? 42 + 34 * level : 32 + 25 * level;
                Tower(item.Directories[j], j + 1, j % 2 == 0 ? -dx : dx, level == 0 ? 8 : 0, n <= 2 ? 21 : n <= 4 ? 15 : 11);
            }
            var label = new Border
            {
                Background = selected ? color : ink, BorderBrush = selected ? Brushes.White : color,
                BorderThickness = new Thickness(selected ? 2 : 1), Width = 188, Height = 42,
                Child = new TextBlock
                {
                    Text = $"#{rank:00}  {item.Name}\n{item.Size}  ·  {Share(item.Bytes, area.Bytes)}",
                    TextTrimming = TextTrimming.CharacterEllipsis, Foreground = selected ? ink : color,
                    FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center
                }
            };
            Bind(label, item);
            SetLeft(label, x-94); SetTop(label, y+41); Children.Add(label);
        }
    }

    sealed class Pad : FrameworkElement
    {
        public required Action<DrawingContext> Paint { get; init; }
        protected override void OnRender(DrawingContext dc) => Paint(dc);
    }

    static void Base(DrawingContext dc, int x, int y, Brush color, bool selected)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        var mid = Tone(color, .64);
        Polygon(dc, grid, new Pen(black, 1), new(-100,0), new(0,34), new(100,0), new(100,9), new(0,41), new(-100,9));
        Polygon(dc, Retro.Brush("#17274B"), new Pen(selected ? Brushes.White : mid, selected ? 2 : 1),
            new(0,-34), new(100,0), new(0,34), new(-100,0));
        Polygon(dc, Tone(color, .18), new Pen(mid, 1), new(0,-27), new(83,0), new(0,27), new(-83,0));
        foreach (int s in new[] {-1, 1})
        {
            for (int j = 1; j <= 15; j++)
            {
                int u = s*j*6, v = 35-j*2;
                Box(dc,j % 4 == 0 ? lamp : mid, u-1, v, 3, 3);
                Box(dc,sky,u-1,v-6,2,1);
            }
            for (int j=0; j<3; j++)
            {
                int u=s*(37+j*16),v=20-j*5;
                Box(dc,black,u-1,v-5,3,7);
                Box(dc,Retro.Brush("#136445"),u-4,v-10,8,7);
                Box(dc,Retro.Green,u-3,v-12,5,6);
            }
        }
        dc.Pop();
    }

    static void Building(DrawingContext dc, int x, int y, int w, int h, Brush color, bool mast, bool selected)
    {
        var mid = Tone(color,.64);
        var dim = Tone(color,.32);
        var night = Tone(color,.19);
        Pen dark = new(black,1.2);
        dc.PushTransform(new TranslateTransform(x, y));
        int z = -h;
        Polygon(dc,dim,dark,new(-w,z),new(0,z+w/2),new(0,w/2),new(-w,0));
        Polygon(dc,night,dark,new(w,z),new(0,z+w/2),new(0,w/2),new(w,0));
        var rand = new Random(x + y);
        for(int side=-1;side<=1;side+=2)
        {
            Line(dc,mid,new(side*(w-2),z+2),new(side*(w-2),0));
            for(int j=3;j<w-2;j+=5)
                for(int f=0;f<h-7;f+=7)
                {
                    int py=z+(w-j)/2+4+f;
                    int r=rand.Next(12);
                    Box(dc,r<3 ? lamp : r<7 ? color : r<11 ? mid : sky,j*side-1,py,3,4);
                }
        }
        Line(dc,color,new(0,z+w/2),new(0,w/2));
        Polygon(dc,mid,new Pen(selected ? Brushes.White : color,1.4),new(-w,z),new(0,z-w/2),new(w,z),new(0,z+w/2));
        Polygon(dc,dim,null,new(-w/2,z),new(0,z-w/4),new(w/2,z),new(0,z+w/4));
        Line(dc,sky,new(-w,z),new(0,z+w/2));
        if (mast) Line(dc,sky,new(0,z+1),new(0,z-w/2-10),2);
        if (selected)
        {
            foreach (int s in new[] {-1,1})
            {
                Line(dc,Brushes.White,new(s*(w+2),z-10),new(s*(w+2),z+4),2);
                Line(dc,Brushes.White,new(s*(w+2),z-10),new(s*(w-7),z-10),2);
            }
        }
        dc.Pop();
    }
}
