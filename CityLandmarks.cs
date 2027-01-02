using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static TokuControl.UiLang;

namespace TokuControl;

internal enum CityScene { River, Harbor, Night, Towers }
internal enum DistrictSigns { Names, Totals, Scenic }

// These resources belong to the window. Closing a disk deck releases the decoded sheets.
internal sealed partial class CitySprites
{
    readonly Dictionary<string, BitmapSource> landmarks = [];
    readonly Dictionary<BitmapSource,byte[]> silhouettes = [];
    internal bool UseLandmarks { get; set; } = true;
    static readonly string[] Sheets = ["Leisure", "Works", "Services"];

    BitmapSource Resource(string name, int width)
    {
        if (landmarks.TryGetValue(name, out var known)) return known;
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = width;
        bitmap.UriSource = new Uri($"pack://application:,,,/TokuControl;component/Assets/City/{name}.png");
        bitmap.EndInit();
        bitmap.Freeze();
        return landmarks[name] = bitmap;
    }

    internal BitmapSource Landscape(CityScene scene, bool growing) =>
        Resource((growing ? "Meadow" : "Metropolis")+scene,1248);

    // A transparent corner of a small shop can sit in front of a larger building.
    // Only the painted surface or the nameplate should pick the item under the cursor.
    internal Predicate<Point> Shape(BitmapSource image, Rect bounds, Rect plate)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        if (!silhouettes.TryGetValue(image,out var alpha))
        {
            var pixels = new byte[4*w*h];
            new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(pixels,w*4,0);
            silhouettes[image] = alpha = new byte[w*h];
            for (int i=0;i<alpha.Length;i++) alpha[i]=pixels[i*4+3];
        }
        return p => plate.Contains(p) || bounds.Contains(p) &&
            alpha[Math.Min(h-1,(int)((p.Y-bounds.Y)*h/bounds.Height))*w +
                  Math.Min(w-1,(int)((p.X-bounds.X)*w/bounds.Width))] >= 16;
    }

    internal BitmapSource Icon(CityBuilding type, bool night) =>
        Tile(Sheets[type.Slot / 4] + (night ? "Lit" : ""), type.Slot % 4, 2);

    internal BitmapSource Annex(CityBuilding type, int index, bool night) =>
        type.ShopAt(index) is { } shop ? Tile(shop.Sheet,shop.Tile,3) : Icon(type,night);

    internal BitmapSource LotIcon(CityLot lot, bool night) => Annex(lot.Item.Building,lot.Annex,night);

    BitmapSource Tile(string name, int tile, int columns)
    {
        string key = name + tile;
        if (landmarks.TryGetValue(key, out var known)) return known;
        var sheet = Resource(name, columns == 2 ? 512 : 576);
        int w = sheet.PixelWidth / columns, h = sheet.PixelHeight / columns;
        var cut = new CroppedBitmap(sheet, new Int32Rect(tile % columns * w, tile / columns * h, w, h));
        cut.Freeze();
        return landmarks[key] = cut;
    }

    BitmapSource StreetIcon(CityLot lot, bool night)
    {
        string key = $"{lot.Kind}-{night}-{lot.Band}-{lot.Annex}";
        if (landmarks.TryGetValue(key, out var known)) return known;
        var source = LotIcon(lot,night);
        int size = 28 + lot.Band * 2;
        var scaled = new TransformedBitmap(source,
            new ScaleTransform((double)size / source.PixelWidth, (double)size / source.PixelHeight));
        scaled.Freeze();
        return landmarks[key] = scaled;
    }
}

internal sealed partial class DiskMap
{
    internal CitySprites? Art { get; init; }
    internal CityScene Scenery { get; set; } = CityScene.Towers;
    internal DistrictSigns Signs { get; set; } = DistrictSigns.Names;
    BitmapSource? Backdrop;
    static readonly Brush signBlue = Retro.Brush("#EF061431"), signWhite = Retro.Brush("#EEF7FF"),
        floorShade = Retro.Brush("#65141C37"), focusGold = Retro.Brush("#FFDB66");

    internal static int DistrictAnnex(DiskItem node, DiskItem area)
    {
        if (node.Parent?.Parent!=area || node.Rank<1 || node.Rank>ChildLimit) return -1;
        int j = node.Rank-1;
        return node.Building.Code=="game" ? (j+2)%3 : j;
    }

    internal static string BuildingHint(DiskItem node, int annex = -1)
    {
        var label = node.Building.DescriptionAt(annex);
        if (node.Folder && node.Bytes == 0) return label + "  /  0 B";
        if (!node.Folder) return label;
        var neighbors=annex<0 ? node.CompanionTypes() : [];
        string more=neighbors.Length==0 ? "" : "\n"+T("同じ街区の店  ","In this block  ")+
            string.Join(" · ",neighbors.Select(k=>T(k.Ja,k.En)));
        return label + "   " + T("最大 ", "Largest ") + DiskItem.FormatBytes(node.LeadingBytes) +
            "  (" + Share(node.LeadingBytes, node.Bytes) + ")" + more;
    }

    // South-facing entrances in 624 x 496 map coordinates. Positions follow
    // the actual streets, quays and railway. River and Night share a street plan.
    sealed record BlockSite(Point Anchor, params Point[] Corners);
    static readonly BlockSite[] Riverfront =
    [
        new(new(141,166), new(58,145),new(154,85),new(44,193),new(115,78),new(20,146),new(51,93)),
        new(new(280,119), new(214,113),new(377,148),new(284,212),new(238,208),new(343,87),new(221,63)),
        new(new(482,156), new(413,148),new(545,137),new(518,78),new(459,71),new(391,83),new(553,86)),
        new(new(127,368), new(51,353),new(185,343),new(186,297),new(31,312),new(30,414),new(132,452)),
        new(new(362,403), new(280,350),new(425,362),new(349,322),new(268,415),new(375,478),new(240,472)),
        new(new(538,439), new(471,424),new(595,365),new(507,361),new(602,421),new(458,325),new(567,301))
    ];
    static readonly BlockSite[] Waterfront =
    [
        new(new(537,126), new(469,105),new(604,122),new(462,60),new(602,61),new(502,45),new(547,43)),
        new(new(201,110), new(135,105),new(262,80),new(105,142),new(143,64),new(86,94),new(58,144)),
        new(new(352,92), new(292,168),new(422,83),new(410,43),new(296,57),new(447,149),new(331,168)),
        new(new(94,259), new(28,250),new(174,250),new(104,341),new(37,339),new(162,341),new(185,376)),
        new(new(280,358), new(211,343),new(353,344),new(283,252),new(224,253),new(333,247),new(384,298)),
        new(new(475,352), new(411,351),new(541,345),new(456,253),new(591,306),new(525,244),new(593,251))
    ];
    static readonly Brush dayShade=Retro.Brush("#3E122539"), nightShade=Retro.Brush("#26100C2C");
    static readonly Brush outline=Retro.Brush("#D1000A25");

    void DrawDistricts(DiskItem[] items, DiskItem current, DiskItem area)
    {
        if (items.Length > 0 || area.Files > 0) DrawTraffic();
        if (items.Length == 0) return;
        long maximum = Math.Max(1,area.Directories[0].Bytes);
        bool lit = Scenery == CityScene.Night;
        var places = Scenery == CityScene.Harbor ? Waterfront : Riverfront;
        for (int i=0; i<items.Length; i++)
        {
            var item=items[i];
            var place=places[i];
            var color=ColorFor(i);
            void Place(DiskItem node,Point entrance,int annex)
            {
                int cx=(int)entrance.X, floor=(int)entrance.Y;
                bool primary=annex<0, selected=node==current;
                double scale=Math.Sqrt((double)node.Bytes/maximum);
                int size=primary ? 48+(int)Math.Round(28*scale) : 24+(int)Math.Round(9*scale);
                var image=Art!.Annex(node.Building,annex,lit);
                var bounds=new Rect(cx-size/2,floor-size,size,size);
                var probe=new Point(cx,floor-size*.48);
                Rect panel=primary ? SignBounds(cx,floor,node.Name) : Rect.Empty;
                var hit=Art.Shape(image,bounds,panel);
                var companions=primary ? node.CompanionTypes() : [];
                var sideShops=new List<(BitmapSource Art,Rect Bounds,Predicate<Point> Hit)>(companions.Length);
                for (int side=0;side<companions.Length;side++)
                {
                    var shop=Art.Annex(companions[side],side,lit);
                    int w=18+size/14;
                    var rect=new Rect(cx+(side==0?-1:1)*(size/2-3)-w/2,floor-w,w,w);
                    sideShops.Add((shop,rect,Art.Shape(shop,rect,Rect.Empty)));
                }
                bool Inside(Point p)
                {
                    if (hit(p)) return true;
                    foreach (var part in sideShops) if (part.Hit(p)) return true;
                    return false;
                }
                Add(node,probe,selected,dc=>
                {
                    var accent=selected ? focusGold : color;
                    void Facade(BitmapSource picture,Rect rect)
                    {
                        dc.DrawEllipse(floorShade,null,new Point(rect.X+rect.Width*.53,rect.Bottom-1),rect.Width*.51,rect.Width*.09);
                        var mask=new ImageBrush(picture){Stretch=Stretch.Fill};
                        int thickness=primary && rect==bounds ? (selected?4:3) : 2;
                        dc.PushOpacityMask(mask);
                        dc.DrawRectangle(outline,null,Rect.Inflate(rect,thickness+1,thickness+1));
                        dc.Pop();
                        dc.PushOpacityMask(mask);
                        dc.DrawRectangle(accent,null,Rect.Inflate(rect,thickness,thickness));
                        dc.Pop();
                        dc.DrawImage(picture,rect);
                    }
                    Facade(image,bounds);
                    foreach (var part in sideShops) Facade(part.Art,part.Bounds);
                    if (!primary)
                    {
                        Box(dc,black,cx-8,floor-2,16,4);
                        Box(dc,color,cx-7,floor-1,14,2);
                        return;
                    }
                    if (selected)
                        Polygon(dc,focusGold,new Pen(black,2),new(cx-8,bounds.Top-7),new(cx,bounds.Top+2),new(cx+8,bounds.Top-7));
                    if (!panel.IsEmpty) DrawSign(dc,panel,node,area,accent,selected);
                },size,Inside,annex);
                if (primary)
                {
                    var bulb = new Border { Background=selected?focusGold:color,Width=4,Height=4 };
                    SetLeft(bulb,cx-2); SetTop(bulb,bounds.Top+2); lights.Children.Add(bulb);
                }
            }
            Place(item,place.Anchor,-1);
            for(int j=0;j<Math.Min(ChildLimit,item.Directories.Length);j++)
            {
                var child=item.Directories[j];
                Place(child,place.Corners[j],DistrictAnnex(child,area));
            }
        }
    }

    Rect SignBounds(int cx,int floor,string name)
    {
        if(Signs==DistrictSigns.Scenic) return Rect.Empty;
        bool full=Signs==DistrictSigns.Totals;
        int width=full ? 146 : Math.Clamp(35+name.Take(14).Sum(c=>c<128 ? 9 : 15),76,136);
        return new Rect(Math.Clamp(cx-width/2,3,621-width),floor,width,full?40:22);
    }

    void DrawSign(DrawingContext dc,Rect panel,DiskItem node,DiskItem area,Brush accent,bool selected)
    {
        double left=panel.Left, top=panel.Top, w=panel.Width;
        dc.DrawRectangle(signBlue,new Pen(black,4),panel);
        dc.DrawRectangle(null,new Pen(accent,selected?2.5:1.5),panel);
        Box(dc,accent,left+2,top+2,23,16);
        Text(dc,$"{node.Rank:00}",black,14,left+13,top+10,23);
        Text(dc,node.Name,selected?focusGold:signWhite,15,left+25+(w-25)/2,top+10,w-30);
        if(Signs==DistrictSigns.Totals)
            Text(dc,$"{node.Size} · {Share(node.Bytes,area.Bytes)}",signWhite,14,left+w/2,top+28,w-5);
        if(area.Bytes>0) Box(dc,accent,left+2,panel.Bottom-3,(w-4)*node.Bytes/area.Bytes,2);
    }
}
