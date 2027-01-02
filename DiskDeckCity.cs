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
        activeVenue=Line("",Retro.Cyan,11),folderVenue=Line("",goldStreet,11),folderMix=Line("",Retro.Cyan,11),
        activePath=Line("",pale),activeFile=Line("",Brushes.White,14),activeMeta=Line("",Retro.Amber,14);
    readonly Image model=new(){Width=55,Height=82,Stretch=Stretch.Uniform};
    readonly WrapPanel folderInfo = new(){Margin=new Thickness(6,0,3,4)};
    readonly Canvas beam=new(){IsHitTestVisible=false,ClipToBounds=true};
    readonly Dictionary<CityLot,Button> skyButtons=[],plateButtons=[];
    ByteCitySurface street=null!;
    ByteCityPlan? plan;
    ByteCityPlan.Block? district;
    CityLot? chosen;
    FrameworkElement traditionalCity=null!,traditionalRadar=null!;
    Button switchView=null!,dayNight=null!,prevLot=null!,nextLot=null!,prevSky=null!,nextSky=null!;
    Button facades=null!,showGuide=null!,mapSigns=null!,growthMode=null!,replayGrowth=null!;
    readonly UniformGrid guide = new() { Columns=2, Rows=6, Margin=new Thickness(3), Visibility=Visibility.Collapsed };
    readonly Dictionary<CityBuilding, Border> guideCells = [];
    readonly ComboBox landscape = new() { Width=94, Height=23, Margin=new Thickness(2), FontSize=12 };
    TextBlock rightTitle=null!;
    bool streetMode=true, openSky=true,fromStreet,syncing;
    bool compactMap;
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
        foreach (var name in new[] { T("川辺","River"), T("港町","Harbor"), T("夜景","Night"), T("ビル図","Towers") })
            landscape.Items.Add(name);
        landscape.SelectedIndex = (int)city.Scenery;
        landscape.ToolTip = T("容量図の景色。建物はフォルダー内で容量が最大の種類を表します。",
            "Folder map scene. Buildings show the largest file type by total size.");
        AutomationProperties.SetName(landscape,T("容量図の景色","Folder map scene"));
        landscape.SelectionChanged += (_,_) =>
        {
            if (landscape.SelectedIndex < 0) return;
            city.Scenery = (CityScene)landscape.SelectedIndex;
            RefreshDistricts();
        };
        mapSigns=Small("", "", () =>
        {
            city.Signs = city.Signs switch
            {
                DistrictSigns.Names => DistrictSigns.Totals,
                DistrictSigns.Totals => DistrictSigns.Scenic,
                _ => DistrictSigns.Names
            };
            RefreshDistricts();
        });
        growthMode=Small("", "", () =>
        {
            city.GrowingCity=!city.GrowingCity;
            RefreshDistricts();
        });
        growthMode.Foreground=Retro.Green;
        replayGrowth=Small("", "", () =>
        {
            if (city.Replaying) city.EndGrowth();
            else city.GrowFrom(default);
        });
        replayGrowth.Foreground=goldStreet;
        ToolTipService.SetShowOnDisabled(replayGrowth,true);
        // Only the map column changes width. Keep the map title and each
        // action in the bar at the smallest supported window size.
        main.SizeChanged+=(_,_) =>
        {
            compactMap=main.ColumnDefinitions[1].ActualWidth<430;
            landscape.Width=compactMap ? 78 : 94;
            replayGrowth.Width=compactMap ? 25 : (UiLang.En ? 106 : 90);
            UpdateGrowthControls();
        };
        UpdateSignsButton();
        facades = Small(T("ビル図","TOWERS"),T("ファイルの種類別の施設と従来のビルを切り替え",
            "Switch between file-type landmarks and original towers"), () =>
        {
            sprites.UseLandmarks = !sprites.UseLandmarks;
            facades.Content = sprites.UseLandmarks ? T("ビル図","TOWERS") : T("施設","VENUES");
            RefreshBuildings();
        });
        dayNight=Small(T("夜景","NIGHT"),T("昼夜を切り替え","Switch day and night"),()=>
        {
            night=!night; dayNight.Content=night?T("昼景","DAY"):T("夜景","NIGHT");
            RefreshBuildings();
        });
        showGuide=Small(T("図鑑","KEY"),T("ファイルの種類と建物の対応を表示","Show the file type and building key"),()=>
        {
            guide.Visibility = guide.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            UpdateGuide(); UpdateMotion();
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
        foreach (var line in new[]{activeFile,activePath,activeMeta,activeVenue}) line.Margin=new Thickness(6,3,2,3);
        details.Children.Add(Retro.Col(activeFile,activePath,activeMeta,activeVenue));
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
    void UpdateSignsButton()
    {
        mapSigns.Visibility = CityVisible || city.Scenery==CityScene.Towers ? Visibility.Collapsed : Visibility.Visible;
        string label = city.Signs switch
        {
            DistrictSigns.Names => T("看板・街名","Signs · Names"),
            DistrictSigns.Totals => T("看板・容量","Signs · Sizes"),
            _ => T("看板なし","No signs")
        };
        mapSigns.Content=label;
        mapSigns.ToolTip=T("街名 → 容量 → 看板なし の順で切り替えます。\n色付きの下線がある店は子フォルダーです。\n大きい建物の両脇に付く店は同じフォルダーを選びます。",
            "Cycle through names, sizes and no signs.\nA shop with a colored underline is a subfolder.\nStorefronts attached to a landmark select the same folder.");
        AutomationProperties.SetName(mapSigns,label);
        UpdateGrowthControls();
    }
    void UpdateGrowthControls()
    {
        bool scenery=!CityVisible && city.Scenery!=CityScene.Towers;
        growthMode.Visibility=scenery ? Visibility.Visible : Visibility.Collapsed;
        bool dynamicMap=scenery && city.GrowingCity;
        replayGrowth.Visibility=dynamicMap ? Visibility.Visible : Visibility.Collapsed;
        if (!scenery || snapshot==null || area==null) return;
        var shown=city.Displayed;
        string label = !dynamicMap ? T("固定の街","Fixed town") :
            city.Replaying ? T($"建設 {shown.Count}棟",$"Build {shown.Count}") :
            T($"連動 {shown.Count}棟",$"Auto {shown.Count}");
        string action=city.Replaying ? T("現在に戻す","Show current") : T("▶ 発展を見る","▶ Grow town");
        growthMode.Content=compactMap && dynamicMap ? T($"{shown.Count}棟",$"{shown.Count} bldg") : label;
        replayGrowth.Content=compactMap ? city.Replaying ? "■" : "▶" : action;
        replayGrowth.IsEnabled=motion && city.Development.Count>0;
        AutomationProperties.SetName(growthMode,label);
        AutomationProperties.SetName(replayGrowth,action);
        var final=city.Development;
        growthMode.ToolTip=dynamicMap ?
            T($"この範囲の {area.Files:N0} ファイルで住宅 {final.Homes} 棟、{area.Size} で商業施設 {final.Commerce} 棟。\n容量が増えると一部が高層化します。棟数は規模を表す目安です。\nクリックで従来の固定の街に切り替えます。",
              $"Map area · {area.Files:N0} files → {final.Homes} homes, {area.Size} → {final.Commerce} businesses.\nLarger totals also raise the skyline. Building counts are illustrative.\nClick to switch to the original fixed town.") :
            T("クリックで住宅をファイル数や容量に連動させます。","Click to grow the town with file count and logical size.");
        replayGrowth.ToolTip=action+"\n"+(final.Count==0 ? T("範囲にファイルがあると住宅が建ちます。","Homes appear when the map contains files.") :
            !motion ? T("FX をオンにすると発展の様子を見られます。","Enable FX to watch the town grow.") :
            T("草地から今の街までを再現する演出です。過去のファイル履歴は保存しません。",
              "Build from grassland to the current map. This is a simulation. No file history is saved."));
    }
    void RefreshDistricts()
    {
        UpdateSignsButton();
        if (snapshot == null || CityVisible) return;
        firstItem=null; lastPick=null; rightPress=null;
        city.Draw(area.Directories.Skip(page*PageSize).Take(PageSize).ToArray(),current,area);
        InspectFolder(null);
        UpdateMotion(); UpdateGuide();
    }
    void RefreshBuildings()
    {
        groundPage = -1;
        BuildPlates();
        PaintLots(); PaintDetail(); PaintSky(); HighlightLots(); UpdateGuide();
    }
    void UpdateGuide()
    {
        bool key = guide.Visibility == Visibility.Visible;
        rightTitle.Text = key ? T("  建物図鑑","  BUILDINGS") : CityVisible ? T("  住所プレート","  ADDRESS PLATES") : "  DISK RADAR";
        showGuide.Content = key ? T("戻す","BACK") : T("図鑑","KEY");
        showGuide.ToolTip = key ? T("元の表示に戻す","Restore previous panel") :
            T("ファイルの種類と建物の対応を表示","Show the file type and building key");
        AutomationProperties.SetName(showGuide,showGuide.ToolTip.ToString()!);
        platePanel.Visibility = CityVisible && !key ? Visibility.Visible : Visibility.Collapsed;
        traditionalRadar.Visibility = !CityVisible && !key ? Visibility.Visible : Visibility.Collapsed;
        if (!key) return;
        guide.Children.Clear(); guideCells.Clear();
        bool lit = CityVisible ? night : city.Scenery == CityScene.Night;
        foreach (var type in CityBuilding.All)
        {
            var icon = new Image { Source=sprites.Icon(type,lit),Width=48,Height=46 };
            var cell = new Border { BorderBrush=edge, Background=streetPanel, BorderThickness=new Thickness(1),
                Margin=new Thickness(1), ToolTip=type.Description,
                Child=new Viewbox { StretchDirection=StretchDirection.DownOnly, Margin=new Thickness(2),
                    Child=Retro.Col(icon,Caption(T(type.Ja,type.En),Retro.Cyan,11),Caption(type.Venue,Brushes.White,12)) } };
            AutomationProperties.SetName(cell,type.Description);
            guide.Children.Add(cell); guideCells[type]=cell;
        }
        MarkGuide(CityVisible ? FocusedCityFile : current);
    }
    DiskItem? FocusedCityFile => chosen?.Item ??
        (selection.Lead is { Folder:false } row && row.Parent==current ? row : null);
    void MarkGuide(DiskItem? item)
    {
        if (guide.Visibility != Visibility.Visible) return;
        foreach (var (type,cell) in guideCells)
        {
            bool focus = type == item?.Building;
            cell.BorderBrush=focus ? goldStreet : edge;
            cell.Background=focus ? selectedTile : streetPanel;
        }
    }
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
    void RefreshCity(bool keepView=false)
    {
        bool on=CityVisible;
        cityPanel.Visibility=dayNight.Visibility=facades.Visibility=on?Visibility.Visible:Visibility.Collapsed;
        traditionalCity.Visibility=landscape.Visibility=on?Visibility.Collapsed:Visibility.Visible;
        UpdateSignsButton();
        switchView.Content=on?T("容量図","RADAR"):T("街並み","CITY");
        AutomationProperties.SetName(switchView,(string)switchView.Content);
        switchView.IsEnabled=plan?.Ranking.Length>0;
        UpdateGuide();
        if (on && keepView && plan!=null)
        {
            district??=plan.Blocks[(chosen??plan.Ranking[0]).Block];
            beam.Children.Clear(); BuildPlates(); PaintLots(); PaintDetail(); PaintSky(); PeekLot(null);
        }
        else if (on && plan!=null)
        {
            if (!fromStreet && listing.SelectedItem is DiskItem { Folder:false } file)
                chosen=plan.Files.GetValueOrDefault(file);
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
        if(plan==null||!CityVisible) return;
        if(!plan.Files.TryGetValue(item,out var lot))
        {
            // A COMMANDER file outside the city still owns the selection and
            // all actions. Never leave another building highlighted for it.
            ClearLotFocus();
            if (revealRow && item.Parent==current) listing.ScrollIntoView(item);
            return;
        }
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
        MarkGuide(f?.Item??FocusedCityFile);
        scope.Text=f!=null ? $"{f.Address}  /  {f.Description}  ·  {f.Item.Name}  ·  {f.Item.Size}" :
            current.FullPath+"   /   "+current.Size;
        scope.ToolTip=f?.Item.FullPath??current.FullPath;
    }
    void PaintDetail()
    {
        var f=chosen;
        if (f==null && selection.Lead is { Folder:false } row && row.Parent==current &&
            plan!=null && !plan.Files.ContainsKey(row))
        {
            activeFile.Text=row.Name;
            activeMeta.Text=T("街並みの対象外  /  ","Outside city  /  ")+row.Size;
            activePath.Text=current.FullPath;
            activePath.ToolTip=activeFile.ToolTip=address.ToolTip=address.Text=row.FullPath;
            amount.Text=row.Size;
            model.Source=null; model.ToolTip=activeMeta.ToolTip=null;
            activeVenue.ToolTip=activeVenue.Text=row.Building.Description;
            return;
        }
        activeFile.Text=f?.Item.Name??T("ファイルを選択","Select a file");
        activeMeta.Text=f==null?"":f.Address+"   "+f.Item.Size;
        activeVenue.Text=f?.Description??"";
        activeVenue.ToolTip=activeMeta.ToolTip=model.ToolTip=f?.Description;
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
        AutomationProperties.SetName(b,$"{f.Address}  {item.Name}  {item.Size}  {f.Description}");
        b.ToolTip = item.FullPath + "\n" + f.Description;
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
            var col=Retro.Col(Caption(f.Number.ToString("00"),Brushes.White,14));
            if (sprites.UseLandmarks)
                col.Children.Add(new Image { Source=sprites.LotIcon(f,night), Height=28, Width=28 });
            col.Children.Add(Caption(f.Item.Size,pale,11));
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
        bool subset=plan.Source.Root.Files>total;
        skyCount.Text=$"{start+1}–{Math.Min(start+skyWidth,total)} / "+(subset?T("上位 ","Top "):"")+$"{total:N0}";
        skyCount.ToolTip=subset?T("街並みには容量の大きいファイルを表示します。左の一覧で他のファイルも選べます。",
            "The city shows the largest files. Select any file in the left list."):null;
        skyRow.Columns=skyWidth;
        var sky=new ImageBrush(sprites.Image((night?"Night":"Day")+"Sky")) {Stretch=Stretch.Fill};
        skyRow.Background=sky;
        foreach(var f in plan.Ranking.Skip(start).Take(skyWidth))
        {
            var button=LotButton(f,true);
            var image=new Image { Source=sprites.UseLandmarks ? sprites.LotIcon(f,night) : sprites.Image("Sky"+f.Kind+f.Band),
                Height=55, Width=64, Stretch=Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image,sprites.UseLandmarks ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
            var c=Retro.Col(Caption($"#{f.Rank:00}"+(sprites.UseLandmarks ? "  "+f.Address : ""),Retro.Cyan,11),image,
                Caption(sprites.UseLandmarks ? f.Venue : Symbol(f.Kind)+" "+f.Address,Brushes.White,11),
                Caption(f.Item.Size,goldStreet,12));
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
