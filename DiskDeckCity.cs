using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using static TokuControl.UiLang;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    readonly CitySprites sprites=new();
    readonly Grid cityPanel=new(),platePanel=new();
    readonly UniformGrid skyRow=new() { Rows=1,Height=106 },plates=new() { Rows=4,Columns=4 };
    readonly TextBlock skyCount=Line("",Retro.Cyan),blockName=Line("",Retro.Cyan,14),
        activePath=Line("",pale),activeFile=Line("",Brushes.White,14),activeMeta=Line("",Retro.Amber,14);
    readonly Image model=new(){Width=55,Height=82,Stretch=Stretch.Uniform};
    readonly Canvas beam=new(){IsHitTestVisible=false,ClipToBounds=true};
    readonly Dictionary<CityLot,Button> skyButtons=[],plateButtons=[];
    ByteCitySurface street=null!;
    ByteCityPlan? plan;
    ByteCityPlan.Block? district;
    CityLot? chosen;
    FrameworkElement traditionalCity=null!,traditionalRadar=null!;
    Button switchView=null!,dayNight=null!,prevLot=null!,nextLot=null!,prevSky=null!,nextSky=null!;
    TextBlock rightTitle=null!;
    bool streetMode=true, openSky=true,fromStreet,syncing;
    int skyPage,skyWidth=6,groundPage=-1;
    bool CityVisible => streetMode && plan?.Ranking.Length>0;
    static readonly Brush goldStreet=Retro.Brush("#FFDC70"),streetPanel=Retro.Brush("#10283D"),
        harbor=Retro.Brush("#AA05213A"),selectedTile=Retro.Brush("#E1493B24");

    static Button Small(string text,string hint,Action act)
    {
        var b=Retro.Button(text,hint,act);
        b.Padding=new Thickness(5,1,5,1); b.MinHeight=21; b.FontSize=11; b.Margin=new Thickness(2);
        return b;
    }

    void BuildCity()
    {
        street=new(sprites) { Focusable=true };
        street.Select=(lot,_)=> { street.Focus(); FileGesture(lot.Item,Order.Address); };
        street.PreviewKeyDown+=(_,e)=> { if((chosen?.Item??selection.Lead) is { } item) ItemKey(item,street,e); };
        street.Menu=RightPick;
        street.Peek=PeekLot;
        street.Folder=FolderGesture;
        switchView=Small("",T("街並みと容量図を切り替え","Switch city and folder map"),()=>UseStreet(!streetMode));
        dayNight=Small(T("夜景","NIGHT"),T("昼夜を切り替え","Switch day and night"),()=>
        {
            night=!night; dayNight.Content=night?T("昼景","DAY"):T("夜景","NIGHT");
            groundPage=-1; PaintLots(); PaintDetail(); PaintSky();
        });
        var panel=new DockPanel();
        var nav=new DockPanel { Background=streetPanel };
        var toggle=Small(T("空の索引 ▾","INDEX ▾"),T("容量順の索引を開閉","Show or hide the size index"),()=>
        {
            openSky=!openSky; PaintSky(); beam.Children.Clear();
        });
        prevSky=Small("‹",T("前の順位","Previous ranks"),()=> { skyPage--;PaintSky(); });
        nextSky=Small("›",T("次の順位","Next ranks"),()=> { skyPage++;PaintSky(); });
        var zoom=Retro.Row(Small("−",T("縮小","Zoom out"),()=>street.ZoomTo(street.Zoom/100d-.5)),
            Small("1:1",T("全体を表示","Fit city"),()=>street.ZoomTo(1)),
            Small("+",T("拡大","Zoom in"),()=>street.ZoomTo(street.Zoom/100d+.5)));
        DockPanel.SetDock(zoom,Dock.Right);nav.Children.Add(zoom);
        nav.Children.Add(toggle);nav.Children.Add(prevSky);nav.Children.Add(nextSky);
        nav.Children.Add(skyCount);
        DockPanel.SetDock(nav,Dock.Top);panel.Children.Add(nav);
        DockPanel.SetDock(skyRow,Dock.Top);panel.Children.Add(skyRow);
        panel.Children.Add(new Viewbox { Child=street,Stretch=Stretch.Uniform });
        cityPanel.Children.Add(panel);cityPanel.Children.Add(beam);
        cityPanel.SizeChanged+=(_,e)=>
        {
            int count=Math.Clamp((int)(e.NewSize.Width/89),3,8);
            beam.Children.Clear();
            if (count!=skyWidth)
            {
                skyWidth=count;
                skyPage=((chosen?.Rank??1)-1)/skyWidth;
                if (CityVisible) PaintSky();
            }
        };

        var right=new DockPanel { Background=navy,Margin=new Thickness(4) };
        var details=new DockPanel{ Background=streetPanel };
        RenderOptions.SetBitmapScalingMode(model,BitmapScalingMode.NearestNeighbor);
        DockPanel.SetDock(model,Dock.Right);details.Children.Add(model);
        details.Children.Add(Retro.Col(activeFile,activePath,activeMeta));
        var picker=new DockPanel();
        prevLot=Small("‹",T("前の街区","Previous block"),()=>MoveDistrict(-1));
        nextLot=Small("›",T("次の街区","Next block"),()=>MoveDistrict(1));
        DockPanel.SetDock(nextLot,Dock.Right);picker.Children.Add(nextLot);picker.Children.Add(prevLot);picker.Children.Add(blockName);
        DockPanel.SetDock(details,Dock.Top);right.Children.Add(details);
        DockPanel.SetDock(picker,Dock.Top);right.Children.Add(picker);
        var tip=Line(T("Ctrl 追加・解除  /  Shift 番地順","Ctrl toggle · Shift address range"),pale,11);
        tip.TextWrapping=TextWrapping.Wrap;tip.ToolTip=tip.Text;
        DockPanel.SetDock(tip,Dock.Bottom);right.Children.Add(tip);
        right.Children.Add(plates);platePanel.Children.Add(right);
        Closed+=(_,_)=> { street.Motion(false);sprites.Dispose(); };
    }
    bool night;
    internal void UseStreet(bool on)
    {
        lastPick=null; firstItem=null;
        if(streetMode!=on && snapshot!=null) ClearSelection();
        streetMode=on;
        if(snapshot!=null) RefreshCity();
    }
    void MoveDistrict(int direction)
    {
        if (district==null||plan==null) return;
        int i=district.Index+direction;
        if(i<0 || i>=plan.Districts.Length) return;
        if(selection.Count==0) { ShowLot(plan.Districts[i].Lots.MinBy(f=>f.Number)); return; }
        district=plan.Districts[i]; BuildPlates(); PaintLots(); HighlightLots(); beam.Children.Clear();
    }
    void RefreshCity()
    {
        bool on=CityVisible;
        cityPanel.Visibility=platePanel.Visibility=dayNight.Visibility=on?Visibility.Visible:Visibility.Collapsed;
        traditionalCity.Visibility=traditionalRadar.Visibility=on?Visibility.Collapsed:Visibility.Visible;
        switchView.Content=on?T("容量図","RADAR"):T("街並み","CITY");
        AutomationProperties.SetName(switchView,(string)switchView.Content);
        switchView.IsEnabled=plan?.Ranking.Length>0;
        rightTitle.Text=on?T("  住所プレート","  ADDRESS PLATES"):"  DISK RADAR";
        if (on && plan!=null)
        {
            if (!fromStreet && listing.SelectedItem is DiskItem file && plan.Files.TryGetValue(file,out var selectedLot))
                chosen=selectedLot;
            else if (!fromStreet && plan.First.TryGetValue(current,out var first))
            {
                chosen=first;
                if (snapshot?.Demo==true && current.Name=="Documents")
                    chosen=plan.Ranking.FirstOrDefault(l=>l.Item.Name=="Notes-03.dat")??first;
            }
            if (!fromStreet && !plan.First.ContainsKey(current)) chosen=null;
            ShowLot(chosen);
        }
        else { beam.Children.Clear();InspectFolder(null); }
        UpdateMotion(); ShowState();
    }

    void ShowLot(CityLot? f)
    {
        if (plan==null || !CityVisible) return;
        chosen=f;beam.Children.Clear();
        var last=district;
        district=plan.Blocks[(f??plan.Ranking[0]).Block];
        if (district!=last) BuildPlates();
        PaintLots(); PaintDetail();
        int pageNumber=((chosen?.Rank??1)-1)/skyWidth;
        if (skyPage!=pageNumber || f!=null && !skyButtons.ContainsKey(f) || skyButtons.Count==0)
        {skyPage=pageNumber; PaintSky();}
        HighlightLots();
        PeekLot(null);
    }
    void SelectLot(DiskItem item,bool fromSky=false) =>
        ChooseItem(item,fromSky?Order.Size:Order.Address,ModifierKeys.None);
    void FocusFile(DiskItem item,bool fromSky,bool revealRow)
    {
        if(plan==null||!plan.Files.TryGetValue(item,out var lot)||!CityVisible) return;
        if (item.Parent!=current && item.Parent!=null)
        {
            fromStreet=true; chosen=lot;
            try { SelectFolder(item.Parent); }
            finally { fromStreet=false; }
        }
        else ShowLot(lot);
        if(revealRow) listing.ScrollIntoView(item);
        if (fromSky && motion && skyButtons.TryGetValue(lot,out var source)) Illuminate(source);
    }
    void PeekLot(CityLot? f)
    {
        if (!CityVisible || plan==null) return;
        scope.Text=f!=null ? $"{f.Address}  /  {f.Item.Name}  ·  {f.Item.Size}" :
            current.FullPath+"   /   "+current.Size;
        scope.ToolTip=f?.Item.FullPath??current.FullPath;
    }
    void PaintDetail()
    {
        var f=chosen;
        activeFile.Text=f?.Item.Name??T("ファイルを選択","Select a file");
        activeMeta.Text=f==null?"":f.Address+"   "+f.Item.Size;
        activePath.Text=f==null?"":$"#{f.Rank:00}  ·  "+f.Item.Parent?.FullPath;
        activePath.ToolTip=activeFile.ToolTip=f?.Item.FullPath;
        model.Source=f==null?null:sprites.Building(f,night?"Night":"Day",2);
        address.Text=f?.Item.FullPath??current.FullPath;address.ToolTip=address.Text;
        amount.Text=f?.Item.Size??current.Size;
    }

    void PaintLots()
    {
        if (plan==null || district==null) return;
        int group=district.Id/6;
        if (groundPage!=group)
        {
            groundPage=group;
            street.SetPage(Enumerable.Range(group*6,6).Where(plan.Blocks.ContainsKey).Select(i=>plan.Blocks[i]),night);
        }
        street.FocusLot(chosen);
    }
    void HighlightLots()
    {
        foreach(var (lot,b) in skyButtons.Concat(plateButtons))
        {
            bool focus=chosen==lot;
            bool member=selection.Contains(lot.Item);
            b.Background=focus?selectedTile:member?marked:skyButtons.GetValueOrDefault(lot)==b?harbor:streetPanel;
            b.Foreground=focus?goldStreet:Brushes.White;
            b.BorderBrush=focus?goldStreet:member?markedBorder:edge;
        }
    }
    Button LotButton(CityLot f,bool sky)
    {
        var item=f.Item;
        var b=Small(f.Address,item.FullPath,()=>FileGesture(item,sky?Order.Size:Order.Address));
        b.Tag=item;
        b.Margin=new Thickness(1.5);b.Padding=new Thickness(0);
        AutomationProperties.SetName(b,$"{f.Address}  {item.Name}  {item.Size}");
        if (sky) b.ToolTip=null;
        b.MouseEnter+=(_,_)=>PeekLot(f);
        b.MouseLeave+=(_,_)=>PeekLot(null);
        b.GotKeyboardFocus+=(_,_)=>PeekLot(f);
        b.LostKeyboardFocus+=(_,_)=>PeekLot(null);
        AttachActions(b,item);
        return b;
    }
    static TextBlock Caption(string value,Brush brush,double size) => new()
    {
        Text=value,FontSize=size,Foreground=brush,HorizontalAlignment=HorizontalAlignment.Center,
        TextTrimming=TextTrimming.CharacterEllipsis, FontWeight=FontWeights.Bold
    };
    void BuildPlates()
    {
        if (plan==null || district==null) return;
        blockName.Text=district.Label; blockName.ToolTip=district.Group.FullPath;
        prevLot.IsEnabled=district.Index>0;nextLot.IsEnabled=district.Index<plan.Districts.Length-1;
        plates.Children.Clear();plateButtons.Clear();
        for(int i=1;i<=16;i++)
        {
            var f=district.Lots.Find(t=>t.Number==i);
            if (f==null) { plates.Children.Add(new Border{Background=streetPanel,Opacity=.32,Margin=new(2)}); continue; }
            var b=LotButton(f,false);
            var col=Retro.Col(Caption(f.Number.ToString("00"),Brushes.White,14),
                Caption(f.Item.Size,pale,11));
            b.Content=new Viewbox{ Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly,
                Margin=new Thickness(2),Child=col };
            plateButtons.Add(f,b);plates.Children.Add(b);
        }
    }
    static string Symbol(string kind) => kind switch
    {
        "video"=>"▶","game"=>"✚","audio"=>"♫","code"=>"<>","document"=>"▤","image"=>"◩",
        "archive"=>"▥","cache"=>"◉","data"=>"◫","app"=>"⊞",_=>"◇"
    };
    void PaintSky()
    {
        if(plan==null) return;
        beam.Children.Clear();skyRow.Children.Clear();skyButtons.Clear();
        skyRow.Visibility=prevSky.Visibility=nextSky.Visibility=openSky?Visibility.Visible:Visibility.Collapsed;
        if (!openSky) {skyCount.Text=T("容量順","Size");return;}
        int total=plan.Ranking.Length;
        skyPage=Math.Clamp(skyPage,0,Math.Max(0,(total-1)/skyWidth));
        int start=skyPage*skyWidth;
        prevSky.IsEnabled=start>0;nextSky.IsEnabled=start+skyWidth<total;
        skyCount.Text=$"{start+1}–{Math.Min(start+skyWidth,total)} / {total:N0}";
        skyRow.Columns=skyWidth;
        var sky=new ImageBrush(sprites.Image((night?"Night":"Day")+"Sky")) {Stretch=Stretch.Fill};
        skyRow.Background=sky;
        foreach(var f in plan.Ranking.Skip(start).Take(skyWidth))
        {
            var button=LotButton(f,true);
            var image=new Image { Source=sprites.Image("Sky"+f.Kind+f.Band),
                Height=55, Width=64, Stretch=Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
            var c=Retro.Col(Caption($"#{f.Rank:00}",Retro.Cyan,11),image,
                Caption(Symbol(f.Kind)+" "+f.Address,Brushes.White,11),Caption(f.Item.Size,goldStreet,12));
            button.Content=new Viewbox { Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Child=c };
            skyButtons.Add(f,button);skyRow.Children.Add(button);
        }
        HighlightLots();
    }

    void Illuminate(Button source)
    {
        if (!source.IsVisible || !street.IsVisible) return;
        var a=source.TranslatePoint(new Point(source.ActualWidth*.5,source.ActualHeight),beam);
        var b=street.TranslatePoint(street.Destination(),beam);
        var light=new Line { X1=a.X,Y1=a.Y,X2=a.X,Y2=a.Y,
            Stroke=new LinearGradientBrush(Colors.Aqua,Colors.Gold,90),StrokeThickness=3 };
        beam.Children.Clear();beam.Children.Add(light);
        var duration=TimeSpan.FromMilliseconds(550);
        light.BeginAnimation(System.Windows.Shapes.Line.X2Property,new DoubleAnimation(a.X,b.X,duration));
        light.BeginAnimation(System.Windows.Shapes.Line.Y2Property,new DoubleAnimation(a.Y,b.Y,duration));
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(520)){ BeginTime=duration };
        fade.Completed+=(_,_)=>beam.Children.Remove(light);
        light.BeginAnimation(OpacityProperty,fade);
    }
}
