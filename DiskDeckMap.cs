using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TokuControl;

// Paint each district as its own visual. WPF hit-tests the same geometry that
// it draws, including roofs and roads (not an overlapping rectangular bitmap).
internal sealed class DiskMap(bool radar, Action<DiskItem> open) : Canvas
{
    static readonly Brush[] colors = new[]{"#32EAF9", "#BC79FF", "#5AF492", "#FF6FB5", "#FFC252", "#598FFF"}.Select(Retro.Brush).ToArray();
    static readonly Brush ink = Retro.Brush("#020724"), grid = Retro.Brush("#0D2954"),
        black = Retro.Brush("#010716"), sky = Retro.Brush("#A5F6FF"), lamp = Retro.Brush("#FFE582"),
        water = Retro.Brush("#031713"), trace = Retro.Brush("#176A4C"), beam = Retro.Brush("#47FFA6");
    static readonly Typeface font = new("Lucida Console, MS Gothic");
    public static Brush ColorFor(int index) => colors[index % colors.Length];

    internal sealed class Glyph : FrameworkElement
    {
        public required DiskItem Item { get; init; }
        public required Point Probe { get; init; }
        public required bool Selected { get; init; }
        public required Action<DrawingContext> Paint { get; init; }
        protected override void OnRender(DrawingContext dc) => Paint(dc);
    }
    void Add(DiskItem item, Point probe, bool selected, Action<DrawingContext> paint, int z=0)
    {
        var glyph = new Glyph
        {
            Width = Width, Height = Height, Item = item, Probe = probe, Selected = selected, Paint = paint,
            Cursor = Cursors.Hand, ToolTip = item.FullPath + "   " + item.Size
        };
        AutomationProperties.SetName(glyph, item.Name);
        glyph.MouseLeftButtonDown += (_, e) => { e.Handled = true; open(item); };
        SetZIndex(glyph, z);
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

    public void Draw(DiskItem[] items, DiskItem current, long parentBytes)
    {
        Width = radar ? 320 : 624; Height = radar ? 320 : 496;
        ClipToBounds = true;
        Children.Clear();
        if (radar)
        {
            // Remaining arc is the parent folder's loose files and off-page folders.
            double cursor = 0;
            for (int i = 0; i < items.Length; i++)
            {
                var child = items[i]; bool selected = child == current;
                double from = cursor, to = cursor += parentBytes == 0 ? 1d / items.Length : (double)child.Bytes / parentBytes;
                if (to <= from) continue;
                int index = i;
                Add(child, Dial((from+to)/2,91), selected, dc => Sector(dc, from, to, index, child, selected));
            }
            var percent = parentBytes == 0 ? "—" : $"{(double)current.Bytes / parentBytes:P1}";
            var center = new TextBlock
            {
                Text = percent, Width = 94, TextAlignment = TextAlignment.Center,
                Foreground = beam, FontSize = 20, IsHitTestVisible = false
            };
            SetLeft(center, 113); SetTop(center, 151); Children.Add(center);
            return;
        }

        int cols = Math.Min(3, items.Length), rows = items.Length > 3 ? 2 : 1;
        for (int i = 0; i < items.Length; i++)
        {
            int col = i % 3, row = i / 3;
            int x = 312 + 60 * (2 * col + 2 * row - cols - rows + 2);
            int y = 286 + 30 * (2 * row - 2 * col + cols - rows);
            int index = i;
            var item = items[i]; bool selected = item == current;
            int height = 28 + (int)(105 * Math.Sqrt((double)item.Bytes / Math.Max(1,items[0].Bytes)));
            Add(item,new Point(x,y-height),selected,dc => District(dc,x,y,height,index,selected),y);
            // Keep labels in the empty space beyond the skyline or the plinth.
            // A rear tower must never lose its name to a nearer district.
            int signY = row == 0 ? y-Math.Max(height,98)-47 : y+98;
            var wire = new System.Windows.Shapes.Line
            {
                X1 = x, X2 = x, Y1 = signY, Y2 = row == 0 ? y-height-23 : y+60,
                Stroke = selected ? Brushes.White : ColorFor(i), StrokeThickness = 1.5, IsHitTestVisible = false
            };
            SetZIndex(wire,500); Children.Add(wire);
            var sign = new Border
            {
                Background = selected ? ColorFor(i) : ink, BorderBrush = selected ? Brushes.White : ColorFor(i),
                BorderThickness = new Thickness(selected ? 2 : 1), Width = 112, Height = 26,
                Child = new TextBlock
                {
                    Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = selected ? ink : ColorFor(i),
                    FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center
                },
                Cursor = Cursors.Hand, ToolTip = item.FullPath
            };
            sign.MouseLeftButtonDown += (_, e) => { e.Handled = true; open(item); };
            SetZIndex(sign,501); SetLeft(sign,x-56); SetTop(sign,signY-13); Children.Add(sign);
        }
    }

    static void Sector(DrawingContext dc, double start, double end, int i, DiskItem item, bool selected)
    {
        void Band(double a, double b, int r, int outer, Brush color)
        {
            if (b <= a) return;
            int count = (int)Math.Ceiling((b-a)*180);
            var points = new Point[(count+1)*2];
            for (int j=0; j<=count; j++)
            {
                double t = a+(b-a)*j/count;
                points[j] = Dial(t,outer); points[points.Length-1-j] = Dial(t,r);
            }
            Polygon(dc,color,new Pen(water,1.3),points);
        }
        var fill = selected ? ColorFor(i) : Tone(beam, .92-i*.07);
        Band(start,end,51,109,fill);
        double cursor = start;
        int stripe = 0;
        if (item.Bytes > 0)
            foreach (var sub in item.Children.Take(14))
            {
                double next = cursor + (end-start)*sub.Bytes/item.Bytes;
                Band(cursor,next,109,140,Tone(fill, stripe++ % 2 == 0 ? .89 : .54));
                cursor = next;
            }
        Band(cursor,end,109,140,Tone(fill,.64));
        if (end - start > .045)
        {
            var at = Dial((start+end)*.5,80);
            Text(dc,(i+1).ToString("D2"),black,14,at.X,at.Y,27);
        }
        if (selected) Band(start,end,140,145,Brushes.White);
    }

    static void District(DrawingContext dc, int x, int y, int h, int index, bool selected)
    {
        Brush color = ColorFor(index), mid = Tone(color,.64), dim = Tone(color,.32), night = Tone(color,.19);
        Pen dark = new(black,1.2);
        dc.PushTransform(new TranslateTransform(x,y));
        // Raised island, illuminated plinth and lanes.
        Polygon(dc,grid,dark,new(-120,0),new(0,60),new(120,0),new(120,18),new(0,78),new(-120,18));
        for(int s=-1;s<=1;s+=2)
            for(int n=0;n<15;n++)
            {
                int a = s*(8*n+4), b = 62-4*n;
                Box(dc,n%4 == 0 ? lamp : mid,a-2,b,4,3);
                Line(dc,black,new(a,b+5),new(a,b+10));
            }
        Polygon(dc,Retro.Brush("#1A2A52"),new Pen(selected?Brushes.White:mid,selected?3:1),new(0,-59),new(119,0),new(0,59),new(-119,0));
        foreach (int s in new[]{-1,1})
            for (int k=-5;k<6;k++)
            {
                int a = k*10, b = (56-Math.Abs(a)/2)*s;
                Box(dc,sky,a-2,b,3,1);
            }
        Polygon(dc,night,new Pen(color,1.4),new(0,-51),new(102,0),new(0,51),new(-102,0));
        var rand = new Random(1701 + index);
        // Nine parcels in painter's order. The tallest tower quantizes relative size.
        for(int depth=0;depth<5;depth++)
            for(int a=0;a<=2;a++)
            {
                int b = depth-a;
                if(b<0 || b>2) continue;
                int u=(a-b)*34, v=(depth-2)*17;
                bool main = depth==2 && a==1;
                int tall=main?h:(int)(h*(.21 + rand.NextDouble()*.45)) + (depth<=1?16:0);
                int w=main?32:rand.Next(9,15)*2, z=v-tall;
                Polygon(dc,dim,dark,new(u-w,z),new(u,z+w/2),new(u,v+w/2),new(u-w,v));
                Polygon(dc,night,dark,new(u+w,z),new(u,z+w/2),new(u,v+w/2),new(u+w,v));
                for(int side=-1;side<=1;side+=2)
                {
                    Line(dc,mid,new(u+side*(w-2),z+2),new(u+side*(w-2),v));
                    for(int j=4;j<w-2;j+=5)
                        for(int f=0;f<tall-7;f+=7)
                        {
                            int py=z+(w-j)/2+4+f;
                            int r=rand.Next(12);
                            Box(dc,r<3 ? lamp : r<7 ? color : r<11 ? mid : sky,u+j*side-1,py,3,4);
                        }
                }
                Line(dc,color,new(u,z+w/2),new(u,v+w/2));
                Polygon(dc,mid,new Pen(color,1.2),new(u-w,z),new(u,z-w/2),new(u+w,z),new(u,z+w/2));
                Polygon(dc,dim,null,new(u-11,z),new(u,z-5),new(u+11,z),new(u,z+5));
                Line(dc,sky,new(u-w,z),new(u,z+w/2));
                if (main || (depth==1 && a==0))
                {
                    int mast=main?22:12;
                    Line(dc,sky,new(u,z+1),new(u,z-mast),2);
                    Box(dc,Retro.Red,u-2,z-mast-3,5,5);
                    Box(dc,Brushes.White,u,z-mast-2,2,2);
                }
            }
        foreach (int side in new[]{-1,1})
            for(int k=0;k<5;k++)
            {
                int u=side*(54+11*k),v=53-Math.Abs(u)/2;
                Box(dc,black,u-1,v-7,3,8);
                if(k%2==0)
                {
                    Box(dc,Retro.Brush("#136445"),u-4,v-13,8,7);
                    Box(dc,Retro.Green,u-3,v-15,5,6);
                }
                else { Box(dc,lamp,u-2,v-11,5,5); }
            }
        if (selected)
        {
            for (int side=-1;side<=1;side+=2)
            {
                int u=side*82;
                Line(dc,Brushes.White,new(u,-h),new(u,-h+18),3);
                Line(dc,Brushes.White,new(u,-h),new(u-side*18,-h),3);
            }
        }
        dc.Pop();
    }
}
