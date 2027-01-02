using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static TokuControl.UiLang;

namespace TokuControl;

// Pixel art exported from the approved offline design. Only decode the
// building bands in view. No browser bridge, remote assets or file thumbnails.
internal sealed partial class CitySprites : IDisposable
{
    readonly ZipArchive archive=new(ByteCityPlan.OpenArt(),ZipArchiveMode.Read);
    readonly Dictionary<string,BitmapSource> cached=[];
    internal BitmapSource Image(string name)
    {
        if (cached.TryGetValue(name,out var img)) return img;
        // WIC may defer decoding a non-seekable ZIP entry even with OnLoad.
        using var input=archive.GetEntry(name+".png")!.Open();
        using var stream=new MemoryStream();
        input.CopyTo(stream);
        stream.Position=0;
        var bitmap=new BitmapImage();
        bitmap.BeginInit(); bitmap.CacheOption=BitmapCacheOption.OnLoad;
        bitmap.StreamSource=stream; bitmap.EndInit(); bitmap.Freeze();
        if(cached.Count>=124) cached.Clear();
        cached.Add(name,bitmap);
        return bitmap;
    }
    internal BitmapSource Building(CityLot file,string theme,int mode)
    {
        if (UseLandmarks)
        {
            if (mode == 2) return LotIcon(file,theme=="Night");
            return StreetIcon(file,theme=="Night");
        }
        var image=Image(theme+file.Kind+file.Band);
        int w=image.PixelWidth/4,h=image.PixelHeight/3;
        var cut=new CroppedBitmap(image,new Int32Rect(file.Variant*w,mode*h,w,h));
        cut.Freeze(); return cut;
    }
    public void Dispose() { cached.Clear();landmarks.Clear();silhouettes.Clear();archive.Dispose(); }
}

internal sealed class ByteCitySurface : FrameworkElement
{
    internal const int W=1152,H=736;
    static readonly Brush honey=Retro.Brush("#FFDC70"),ink=Retro.Brush("#081A2B"),mint=Retro.Brush("#71FFE3");
    static readonly Typeface font=new(new FontFamily("Consolas, Yu Gothic UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
    static readonly Pen gold=new(honey,3),hoverPen=new(mint,2);
    readonly CitySprites art;
    readonly DispatcherTimer timer=new() { Interval=TimeSpan.FromMilliseconds(90) };
    readonly List<Building> lots=[];
    BitmapSource[] cars=[];
    BitmapSource? terrain,frontLayer,train,park;
    readonly List<(ByteCityPlan.Block block,Rect rect)> signs=[];
    internal IReadOnlySet<DiskItem>? Marked;
    internal Action? Clear;
    internal Action<CityLot,bool>? Select;
    internal Action<DiskItem,Point?>? Menu;
    internal Action<CityLot?>? Peek;
    internal Action<DiskItem>? Folder;
    string theme="Day";
    CityLot? active,hot;
    double zoom=1,offsetX,offsetY,time;
    Point? down;
    double startX,startY;
    bool dragged;
    internal bool Night => theme=="Night";
    internal int Zoom => (int)(zoom*100);

    sealed class Building
    {
        public readonly CityLot Lot;
        public readonly Rect Bounds,Plate,Flag;
        public readonly BitmapSource Wall,Neon;
        readonly byte[] pixels,lit;
        public readonly int Rise,Roof;
        public readonly BitmapSource Rim;
        public readonly FormattedText Number;
        public Building(CitySprites art,CityLot lot,string theme)
        {
            Lot=lot;
            Wall=art.Building(lot,theme,0);
            Neon=art.Building(lot,theme,1);
            int w=Wall.PixelWidth,h=Wall.PixelHeight;
            Rise=art.UseLandmarks ? h-3 :
                lot.Band==0||lot.Kind=="file"?(int)Math.Round(h*126d/144):(int)Math.Round(h-13d*w/64);
            Bounds=new(lot.X-w/2,lot.Y-Rise,w,h);
            Plate=new(lot.PlateX-8.5,lot.PlateY-7.5,17,15);
            Number=Text(lot.Number.ToString("00"),12,Brushes.White);
            byte[] Alpha(BitmapSource source)
            {
                var buffer=new byte[w*h*4];
                new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0).CopyPixels(buffer,w*4,0);
                var alpha=new byte[w*h];
                for(int i=0;i<alpha.Length;i++) alpha[i]=(byte)(buffer[4*i+3] >= (art.UseLandmarks ? 16 : 1) ? 255 : 0);
                return alpha;
            }
            pixels=Alpha(Wall);lit=ReferenceEquals(Wall,Neon)?(byte[])pixels.Clone():Alpha(Neon);
            Roof=Array.FindIndex(lit,n=>n>0)/w+3;
            Flag=new Rect(Math.Clamp(lot.X-41,2,W-84),Math.Max(1,Bounds.Top+Roof-39),82,25);
            // A thin rim follows the selected sprite. It is part of the hit area.
            var rim=new int[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++)
            {
                int i=y*w+x;
                if(lit[i]==0 && (x>0 && lit[i-1]>0 || x<w-1 && lit[i+1]>0 ||
                    y>0 && lit[i-w]>0 || y<h-1 && lit[i+w]>0)) rim[i]=unchecked((int)0xd8ffdc70);
            }
            Rim=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,rim,w*4); Rim.Freeze();
            for(int i=0;i<rim.Length;i++) if(rim[i]!=0) lit[i]=255;
        }
        internal bool Hit(Point p,bool selected=false) => Bounds.Contains(p) && p.X<Bounds.Right && p.Y<Bounds.Bottom &&
            (selected?lit:pixels)[(int)(p.Y-Bounds.Top)*Wall.PixelWidth+(int)(p.X-Bounds.Left)]!=0;
        internal bool HitLabel(Point p) => Flag.Contains(p) ||
            (Math.Abs(p.X-Lot.X)<=7 && p.Y>=Flag.Bottom && p.Y<=Flag.Bottom+10);
    }

    public ByteCitySurface(CitySprites art)
    {
        this.art=art;
        Width=W; Height=H; ClipToBounds=true;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.NearestNeighbor);
        timer.Tick+=(_,_)=> { time+=.09; InvalidateVisual(); };
        Unloaded+=(_,_)=>timer.Stop();
        MouseLeave+=(_,_)=>Hover(null);
    }
    public void Motion(bool enabled)
    {
        if (enabled) timer.Start(); else timer.Stop();
    }
    static FormattedText Text(string s,double height,Brush color) =>
        new(s,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,font,height,color,1);
    static void Label(DrawingContext g,string s,Rect r,Brush bg,Brush fg,double size)
    {
        var text=Text(s,size,fg); text.MaxTextWidth=r.Width-4; text.MaxLineCount=1;
        text.Trimming=TextTrimming.CharacterEllipsis;
        g.DrawRoundedRectangle(bg,null,r,3,3);
        g.DrawText(text,new Point(r.Left+(r.Width-text.Width)/2,r.Top+(r.Height-text.Height)/2));
    }
    internal void SetPage(IEnumerable<ByteCityPlan.Block> blocks,bool night)
    {
        theme=night?"Night":"Day";
        terrain=art.Image(theme+"Base");frontLayer=art.Image(theme+"Front");
        train=art.Image(theme+"Train");park=art.Image(theme+"Park");
        var sheet=art.Image(theme+"Cars");
        cars=Enumerable.Range(0,4).Select(i=>
        {
            var car=new CroppedBitmap(sheet,new Int32Rect(i*16,0,16,14));
            car.Freeze();
            return (BitmapSource)car;
        }).ToArray();
        signs.Clear(); lots.Clear(); hot=null;
        foreach(var b in blocks)
        {
            var f=b.Lots[0]; signs.Add((b,new(f.Center[0]-74,f.Center[1]+89,148,27)));
            foreach(var lot in b.Lots) lots.Add(new(art,lot,theme));
        }
        lots.Sort((a,b)=>a.Lot.Y!=b.Lot.Y?a.Lot.Y.CompareTo(b.Lot.Y):a.Lot.X.CompareTo(b.Lot.X));
        InvalidateVisual();
    }
    internal void FocusLot(CityLot? f)
    {
        active=f;
        if (f!=null && zoom>1)
        {
            var b=lots.FirstOrDefault(t=>t.Lot==f);
            if(b!=null && (b.Bounds.Left*zoom+offsetX<0 || b.Bounds.Right*zoom+offsetX>W ||
                b.Bounds.Top*zoom+offsetY<36 || f.PlateY*zoom+offsetY>H-12)) ZoomTo(zoom);
        }
        InvalidateVisual();
    }
    internal Point Destination()
    {
        var b=lots.FirstOrDefault(t=>t.Lot==active);
        if(b==null)return new(W/2,H/2);
        return new(b.Lot.X*zoom+offsetX,(b.Bounds.Top+b.Roof)*zoom+offsetY);
    }
    void Clamp()
    {
        offsetX=Math.Clamp(offsetX,W*(1-zoom),0);offsetY=Math.Clamp(offsetY,H*(1-zoom),0);
        InvalidateVisual();
    }
    internal void ZoomTo(double level)
    {
        zoom=Math.Clamp(level,1,4);
        offsetX=W/2-(active?.X??W/2)*zoom;
        offsetY=H/2-((active?.Y??H/2)-20)*zoom;
        Clamp();
    }
    Point World(Point p) => new((p.X-offsetX)/zoom,(p.Y-offsetY)/zoom);
    internal CityLot? At(Point p)
    {
        for(int i=lots.Count-1;i>=0;i--) if(lots[i].Plate.Contains(p)) return lots[i].Lot;
        if(signs.Any(s=>s.rect.Contains(p))) return null;
        var front=lots.FirstOrDefault(t=>t.Lot==active);
        if(front!=null && (front.HitLabel(p) || front.Hit(p,true))) return front.Lot;
        for(int i=lots.Count-1;i>=0;i--) if(lots[i]!=front && lots[i].Hit(p)) return lots[i].Lot;
        return null;
    }
    void Hover(CityLot? f)
    {
        if(hot==f) return;
        hot=f; Peek?.Invoke(hot); InvalidateVisual();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var pos=e.GetPosition(this);
        if(down is Point start && IsMouseCaptured)
        {
            var d=pos-start;
            if (d.Length>6 && zoom>1) dragged=true;
            if (dragged) { offsetX=startX+d.X;offsetY=startY+d.Y;Clamp(); }
            return;
        }
        var p=World(pos);
        Hover(At(p));
        Cursor=hot!=null||signs.Any(s=>s.rect.Contains(p))?Cursors.Hand:zoom>1?Cursors.SizeAll:Cursors.Arrow;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        down=e.GetPosition(this); startX=offsetX;startY=offsetY;dragged=false;
        CaptureMouse(); e.Handled=true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) => down=null;
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (down is not Point start) return;
        var p=World(e.GetPosition(this));
        var from=World(start);
        ReleaseMouseCapture(); e.Handled=true;
        if (dragged) return;
        if (At(p) is CityLot lot && At(from)==lot) Select?.Invoke(lot,false);
        else
        {
            foreach(var s in signs)
                if(s.rect.Contains(p)&&s.rect.Contains(from)) { Folder?.Invoke(s.block.Group); return; }
            if(At(p)==null && At(from)==null && Keyboard.Modifiers==ModifierKeys.None) Clear?.Invoke();
        }
    }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (At(World(e.GetPosition(this))) is CityLot f) { e.Handled=true;Menu?.Invoke(f.Item,null); }
    }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        var p=e.GetPosition(this);
        if (At(World(p)) is CityLot f) { e.Handled=true;Focus();Menu?.Invoke(f.Item,PointToScreen(p)); }
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var p=e.GetPosition(this);var world=World(p);
        zoom=Math.Clamp(zoom+Math.Sign(e.Delta)*.5,1,4);
        offsetX=p.X-world.X*zoom;offsetY=p.Y-world.Y*zoom;Clamp();e.Handled=true;
    }

    protected override void OnRender(DrawingContext g)
    {
        base.OnRender(g);
        if(terrain==null || train==null) return;
        g.PushTransform(new MatrixTransform(zoom,0,0,zoom,offsetX,offsetY));
        g.DrawImage(terrain,new Rect(0,0,W,H));
        for(int i=0;i<12;i++)
        {
            int k=i%4,dir=k%2==0?1:-1,slope=k<2?-1:1,road=i/4-1,lane=road*108+4*dir;
            int start=slope<0?(road==1?288:24+108*road):84-108*road;
            int end=slope<0?528+108*road:600-108*road;
            double progress=(time/(30+k*4)+(i*7%13)/13d)%1;
            double x=(dir>0?start:end)+(end-start)*dir*progress;
            g.DrawImage(cars[k],new Rect(Math.Round(2*x-16),Math.Round(340+lane*2+(x-288)*slope),32,28));
        }
        double track=(time/24+.5)%1;
        g.DrawImage(train,new Rect(-300+W*track+320*track,792-736*track,train.PixelWidth*2,train.PixelHeight*2));
        g.DrawImage(frontLayer,new Rect(0,0,W,H));
        for(int i=0;i<6;i++)
        {
            if(signs.Any(s=>s.block.Id%6==i))continue;
            var c=ByteCityPlan.Atlas.centers[i];
            g.DrawImage(park,new Rect(c[0]-96,c[1]-64,192,128));
        }
        var selected=lots.FirstOrDefault(t=>t.Lot==active);
        var preview=lots.FirstOrDefault(t=>t.Lot==hot);
        bool Occludes(Building t,Building? b) => b!=null && t.Lot.Y>=b.Lot.Y && t.Bounds.IntersectsWith(b.Bounds);
        foreach(var b in lots)
        {
            if(b==selected) continue;
            bool ghost=b!=preview && (Occludes(b,selected)||Occludes(b,preview));
            if(ghost)g.PushOpacity(.27);
            g.DrawImage(b.Wall,b.Bounds);
            if(ghost)g.Pop();
            if(b==preview || Marked?.Contains(b.Lot.Item)==true) g.DrawEllipse(null,hoverPen,new Point(b.Lot.X,b.Lot.Y),b.Bounds.Width*.52,9);
        }
        if(selected is { Lot:var f })
        {
            var at=new Point(f.X,f.Y);
            g.DrawLine(gold,at,new(f.PlateX,f.PlateY));
            g.DrawImage(selected.Rim,selected.Bounds);
            g.DrawImage(selected.Neon,selected.Bounds);
            g.DrawEllipse(null,gold,at,selected.Bounds.Width*.54,Math.Min(11,selected.Rise*.17));
            var flag=selected.Flag;
            Label(g,f.Address,flag,honey,ink,18);
            g.DrawLine(gold,new(f.X-5,flag.Bottom+2),new(f.X,flag.Bottom+8));
            g.DrawLine(gold,new(f.X+5,flag.Bottom+2),new(f.X,flag.Bottom+8));
        }
        foreach(var (block,r) in signs)
            Label(g,block.Label,r,block.Id==active?.Block?honey:ink,block.Id==active?.Block?ink:Brushes.White,16);
        foreach(var t in lots)
        {
            bool chosen=t==selected||t==preview||Marked?.Contains(t.Lot.Item)==true;
            if(chosen)Label(g,t.Lot.Number.ToString("00"),t.Plate,t==selected?honey:mint,ink,12);
            else
            {
                g.DrawRectangle(ink,null,t.Plate);
                g.DrawText(t.Number,new(t.Plate.Left+2,t.Plate.Top));
            }
        }
        g.Pop();
    }
}
