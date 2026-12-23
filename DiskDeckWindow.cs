using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using static TokuControl.UiLang;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    DiskDeckWindow? diskDeck;

    internal void OpenDiskDeck(string? folder = null)
    {
        if (monitorClosing || shuttingDown) return;
        if (diskDeck == null)
        {
            diskDeck = new DiskDeckWindow(settings, preview, RevealInFileDeck);
            diskDeck.Closed += (_, _) => diskDeck = null;
            diskDeck.Show();
            WindowPlacement.OverConsole(this, diskDeck);
        }
        if (diskDeck.WindowState == WindowState.Minimized) diskDeck.WindowState = WindowState.Normal;
        diskDeck.Activate();
        if (folder != null) diskDeck.Analyze(folder);
    }

    async Task<bool> RevealInFileDeck(string folder)
    {
        if (monitorClosing || shuttingDown || fileDeck?.Busy == true) return false;
        OpenFileDeck();
        var deck = fileDeck;
        if (deck == null || deck.Busy) return false;
        var pane = deck.Active;
        await pane.Navigate(folder);
        if (fileDeck != deck || !pane.Ready || !FileDeckIO.Paths.Equals(pane.Folder, folder) || deck.Active != pane) return false;
        if (deck.Side.Visibility != Visibility.Visible) deck.TogglePreview();
        return true;
    }
}

internal sealed partial class DiskDeckWindow : RetroWindow
{
    const int PageSize = 6;
    static readonly Brush navy = Retro.Brush("#030B22"), edge = Retro.Brush("#358FAD"), pale = Retro.Brush("#ADC8E5");
    readonly DiskMap city, radar;
    readonly Button effects;
    bool motion = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    DiskItem? lastPick;
    readonly StackPanel tree = new(), legend = new();
    readonly TextBox path = new()
    {
        Background = navy, Foreground = Retro.Cyan, FontSize = 13, IsReadOnly = true,
        BorderThickness = new Thickness(0), Padding = new Thickness(3,5,3,5)
    };
    readonly TextBlock status = Line("", Retro.Green),
        address = Line("", Brushes.White, 14), amount = Line("", Retro.Green, 15),
        pages = Line("", pale), selectedName = Line("", Brushes.White, 15),
        scope = Line("", pale), counts = Line("", pale), empty = Line("", pale);
    readonly CommanderList listing = new()
    {
        Background = navy, Foreground = Retro.Text, BorderThickness = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Stretch, FontSize = 13
    };
    readonly Button up, back, next, previous, scan, stop, refresh, reveal, emptyBin;
    readonly IDriveRecycleBin? recycleBin;
    readonly Func<string, Task<bool>>? revealInFileDeck;
    readonly DockPanel commands = new() { Margin = new Thickness(4, 3, 4, 0) };
    readonly Grid main = new() { Margin = new Thickness(4) };
    readonly Border welcome;
    readonly Stack<DiskItem> history = new();
    readonly string message;
    DiskSnapshot? snapshot;
    DiskItem current = null!, area = null!;
    CancellationTokenSource? request;
    int page;
    bool closed, opening, handlingBin, pagingFolders;
    internal Task PendingScan { get; private set; } = Task.CompletedTask;
    internal Task PendingReveal { get; private set; } = Task.CompletedTask;

    internal DiskDeckWindow(Settings settings, bool sampleOnly, Func<string, Task<bool>>? openFiles = null,
        IDriveRecycleBin? bin = null)
        : base("disk", "GCM-90   /   DISK DECK", 1140, 666, true)
    {
        Retro.UseConsoleScrollBars(this);
        if (!SystemParameters.HighContrast)
        {
            var tip = new Style(typeof(ToolTip));
            tip.Setters.Add(new Setter(BackgroundProperty, navy));
            tip.Setters.Add(new Setter(ForegroundProperty, Retro.Cyan));
            tip.Setters.Add(new Setter(BorderBrushProperty, edge));
            tip.Setters.Add(new Setter(FontFamilyProperty, FontFamily));
            Resources.Add(typeof(ToolTip), tip);
        }
        recycleBin = sampleOnly ? null : bin ?? new WindowsDriveRecycleBin();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        message = T("ダブルクリック  画像はプレビュー・動画は既定のアプリ・フォルダーは FILE DECK  /  右クリックで操作",
            "Double-click for image preview, default player or FILE DECK  /  Right-click for actions");
        Footer.FontSize = 12; Footer.Foreground = pale;
        Footer.TextTrimming = TextTrimming.CharacterEllipsis; Footer.TextWrapping = TextWrapping.NoWrap;
        city = new DiskMap(false, Pick) { Inspect = InspectFolder };
        radar = new DiskMap(true, Pick) { Inspect = InspectFolder };
        city.Context=radar.Context=RightPick;
        BuildCity();
        // Selecting a child can resize the radar before the second press.
        PreviewMouseLeftButtonDown += SecondPick;
        PreviewMouseRightButtonDown += (_,_)=> { rightPress=null; firstItem=null; lastPick=null; };
        effects = Retro.Button("FX", T("街の灯りとレーダーの動きを切り替え","Toggle city beacons and radar sweep"),
            () => { motion = !motion; UpdateMotion(); });
        effects.FontSize = 11;
        effects.MinHeight = 19;
        effects.Padding = new Thickness(5,1,5,1);
        effects.Foreground = Retro.Cyan;
        StateChanged += (_,_) => UpdateMotion();
        IsVisibleChanged += (_,_) => UpdateMotion();

        revealInFileDeck = openFiles;
        back = Retro.Button(T("戻る","BACK"), T("前の選択","Previous selection"), GoBack);
        up = Retro.Button(T("↑ 親","↑ UP"), T("上の階層へ","Parent folder"), GoUp);
        scan = Retro.Button(T("フォルダー選択","FOLDER"), T("読み取り専用で解析","Analyze a folder, read only"), () => Choose());
        refresh = Retro.Button(T("再解析","RESCAN"), T("同じ範囲を再解析","Scan the same root again"), () =>
        {
            if (snapshot is { Demo:false }) PendingScan = Load(snapshot.Root.Name);
        });
        reveal = Retro.Button("FILE DECK", T("選択中の実フォルダーを FILE DECK で開く","Open the selected local folder in FILE DECK"),
            () => PendingReveal = Reveal());
        reveal.Foreground = Retro.Cyan;
        reveal.Visibility = openFiles == null ? Visibility.Collapsed : Visibility.Visible;
        emptyBin = Retro.Button(T("ごみ箱を空に…", "EMPTY BIN…"),
            T("解析したドライブのごみ箱を確認", "Review the Recycle Bin on the scanned drive"), ReviewBin);
        emptyBin.Foreground = Retro.Amber;
        emptyBin.Margin = new Thickness(3, 3, 12, 3);
        stop = Retro.Button(T("中止","STOP"), T("解析を中止","Cancel analysis"), () => request?.Cancel());
        var demo = Retro.Button("DEMO", T("サンプルに切り替え","Switch to sample data"), ShowSample);
        scan.Visibility = refresh.Visibility = sampleOnly ? Visibility.Collapsed : Visibility.Visible;
        stop.Visibility = Visibility.Collapsed;
        var tools = Retro.Row(emptyBin, reveal, demo, scan, refresh, stop);
        DockPanel.SetDock(tools,Dock.Right); commands.Children.Add(tools);
        commands.Children.Add(back); commands.Children.Add(up); commands.Children.Add(status);
        DockPanel.SetDock(commands,Dock.Top); Layout.Children.Add(commands);

        var select = Retro.Button(T("フォルダーを選んで解析","CHOOSE A FOLDER"), scan.ToolTip.ToString()!, () => Choose());
        select.Foreground = Retro.Cyan; select.Height = 36;
        var sample = Retro.Button(T("デモを試す","EXPLORE DEMO"), demo.ToolTip.ToString()!, ShowSample);
        var intro = Retro.Col(Line("DOS COMMANDER   /   BYTE CITY   /   DISK RADAR", Retro.Green, 16),
            Line(T("ローカルのフォルダーを選ぶと、使用量を街とレーダーで表示します。","Choose a local folder to map its size by district."),Retro.Text,14),
            Line(T("ファイル本体は開かず、名前と論理サイズを読み取ります。","Reads names and logical sizes without opening file contents."),pale),
            select, sample);
        intro.Margin = new Thickness(14);
        welcome = Retro.Box("DISK DECK   /   LOCAL", intro);
        welcome.HorizontalAlignment = HorizontalAlignment.Center; welcome.VerticalAlignment = VerticalAlignment.Center;
        SelectionTools();
        var stage = new Grid { Background = navy };
        Layout.Children.Add(stage);
        stage.Children.Add(welcome);
        main.ColumnDefinitions.Add(new() { Width = new GridLength(25,GridUnitType.Star), MinWidth = 208 });
        main.ColumnDefinitions.Add(new() { Width = new GridLength(51,GridUnitType.Star) });
        main.ColumnDefinitions.Add(new() { Width = new GridLength(24,GridUnitType.Star), MinWidth = 180 });
        stage.Children.Add(main);
        void PanelAt(int col, string name, UIElement element)
        {
            var heading = Line(" " + name, Brushes.White, 15);
            heading.Background = Retro.Brush("#101A43"); heading.Margin = new Thickness(0); heading.Padding = new Thickness(4,7,4,7);
            var panel = new DockPanel { Background = navy };
            var bar = new DockPanel { Background = heading.Background };
            if (col == 1)
            {
                foreach (var tool in new[] {effects,dayNight,switchView})
                { DockPanel.SetDock(tool,Dock.Right); bar.Children.Add(tool); }
            }
            if (col == 2) rightTitle=heading;
            bar.Children.Add(heading);
            var head = new Border { Child = bar, BorderThickness = new Thickness(0,0,0,1), BorderBrush = edge };
            DockPanel.SetDock(head,Dock.Top); panel.Children.Add(head); panel.Children.Add(element);
            var border = new Border { BorderThickness = new Thickness(1), BorderBrush = edge, Child = panel, Margin = new Thickness(2) };
            Grid.SetColumn(border,col); main.Children.Add(border);
        }
        var commander = new DockPanel();
        previous = Retro.Button("<", T("前の街区","Previous districts"), () => ChangePage(-1));
        next = Retro.Button(">", T("次の街区","Next districts"), () => ChangePage(1));
        var paging = Retro.Row(previous,pages,next);
        paging.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var e in new UIElement[]{path,tree,paging,Rule(),counts})
        {
            DockPanel.SetDock(e,Dock.Top); commander.Children.Add(e);
        }
        // Virtualization keeps even a large, flat folder off the UI thread's hot path.
        ScrollViewer.SetHorizontalScrollBarVisibility(listing, ScrollBarVisibility.Disabled);
        listing.ItemTemplate = (DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <DockPanel Margin="0,4" ToolTip="{Binding FullPath}">
                <TextBlock DockPanel.Dock="Right" Margin="4,0,0,0" Foreground="#69E6DC" Text="{Binding Size}"/>
                <TextBlock TextTrimming="CharacterEllipsis" Text="{Binding Name}">
                  <TextBlock.Style>
                    <Style TargetType="TextBlock">
                      <Setter Property="Foreground" Value="#DFE8FD"/>
                      <Style.Triggers>
                        <DataTrigger Binding="{Binding Folder}" Value="True">
                          <Setter Property="Foreground" Value="#FFE871"/>
                          <Setter Property="Cursor" Value="Hand"/>
                        </DataTrigger>
                      </Style.Triggers>
                    </Style>
                  </TextBlock.Style>
                </TextBlock>
              </DockPanel>
            </DataTemplate>
            """);
        WireContents();
        commander.Children.Add(listing); PanelAt(0,"DOS COMMANDER",commander);

        var center = new DockPanel();
        var focus = new DockPanel { Background = Retro.Brush("#101A43"), Margin = new Thickness(4) };
        DockPanel.SetDock(amount, Dock.Right); focus.Children.Add(amount); focus.Children.Add(address);
        DockPanel.SetDock(focus,Dock.Bottom); center.Children.Add(focus);
        DockPanel.SetDock(scope,Dock.Top); center.Children.Add(scope);
        var plane = new Grid { Background = Retro.Brush("#020724") };
        plane.Children.Add(new Viewbox { Child = city });
        empty.Text = T("この階層にサブフォルダーはありません","No subfolders at this level");
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        plane.Children.Add(empty);traditionalCity=plane;
        var views=new Grid();views.Children.Add(plane);views.Children.Add(cityPanel);center.Children.Add(views);
        PanelAt(1,"BYTE CITY",center);

        var right = new DockPanel();
        var labels = Retro.Col(Rule(),selectedName,legend);
        DockPanel.SetDock(labels,Dock.Bottom); right.Children.Add(labels);
        right.Children.Add(new Viewbox { Child = radar, Margin = new Thickness(3) });
        traditionalRadar=right;
        var information=new Grid();information.Children.Add(right);information.Children.Add(platePanel);
        PanelAt(2,"DISK RADAR",information);

        PreviewKeyDown += (_,e) =>
        {
            if (itemBusy) {e.Handled=true;return;}
            if (e.Key == System.Windows.Input.Key.Back) { GoUp(); e.Handled = true; }
            if (e.Key == System.Windows.Input.Key.Escape && request != null) { request.Cancel(); e.Handled = true; }
        };
        Closed += (_,_) => { closed = true; request?.Cancel(); UpdateMotion(); };
        Apply(settings);
        if (sampleOnly) ShowSample(); else ShowState();
    }

    static TextBlock Line(string text, Brush color, double size=12) => new()
    {
        Text = text, Foreground = color, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6,6,6,6)
    };
    static Border Rule() => new() { Height = 1, Background = edge };
    void ShowSample()
    {
        request?.Cancel(); request = null;
        snapshot=streetMode ? ByteCityPlan.Demo() : DiskSnapshot.Sample(); history.Clear();
        SetPlan(new ByteCityPlan(snapshot));
        Navigate(streetMode ? snapshot.Root.Directories.First(d=>d.Name=="Documents") : snapshot.Root.Directories[0]);
    }
    void SetPlan(ByteCityPlan nextPlan)
    {
        selection.Clear(); lastOrder=Order.Contents; rightPress=null;
        plan=nextPlan;groundPage=-1;chosen=null;district=null;firstItem=null;
        skyButtons.Clear();plateButtons.Clear();street.ZoomTo(1);
    }
    void Choose(string? start = null)
    {
        var dialog = new OpenFolderDialog { Title = T("解析するフォルダーを選択","Choose a folder to analyze") };
        if (start != null) dialog.InitialDirectory = start;
        if (dialog.ShowDialog(this) == true) PendingScan = Load(dialog.FolderName);
    }
    internal void Analyze(string folder)
    {
        // A FILE DECK pane at a drive root should never start a whole-drive
        // scan until the user has explicitly confirmed the scope.
        if (Path.GetPathRoot(folder) == folder) Choose(folder);
        else PendingScan = Load(folder);
    }

    async Task Reveal()
    {
        if (snapshot is not { Demo:false } || request != null || opening || revealInFileDeck == null) return;
        var selected = current;
        var shot = snapshot;
        opening = true; ShowState();
        try
        {
            bool valid = await Task.Run(() =>
            {
                try { return VerifiedItem(shot,selected).Folder; }
                catch (Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                { return false; }
            });
            if (closed || selected != current || request != null || snapshot!=shot) return;
            if (valid && await revealInFileDeck(selected.FullPath)) return;
            if (closed || selected != current || request != null) return;
            Footer.Foreground = Retro.Amber;
            Footer.Text = valid ? T("フォルダーを開けません。場所と FILE DECK の処理状況を確認してください。",
                "Cannot open folder. Check the location and whether FILE DECK is busy.") : DiskTarget.Changed().Message;
            Footer.ToolTip = Footer.Text;
        }
        finally
        {
            opening = false;
            reveal.IsEnabled = request == null && snapshot is { Demo:false };
            UpdateBinButton();UpdateStrip();
        }
    }

    async Task Load(string folder, string? success = null)
    {
        var previousPlan=plan;
        string? oldFolder=snapshot is {Demo:false} && snapshot.Root.Name==folder?current.FullPath:null;
        string? oldFile=oldFolder==null || selection.Count!=1?null:selection.Lead?.FullPath;
        request?.Cancel();
        using var task = request = new CancellationTokenSource();
        ShowState();
        string? error = null;
        try
        {
            var result = await Task.Run(() =>
            {
                var id = ScanVolume(folder);
                var scan=DiskSnapshot.Read(folder,task.Token) with { ScanVolumeId=id };
                return new ByteCityPlan(scan,previousPlan,task.Token);
            },task.Token);
            task.Token.ThrowIfCancellationRequested();
            if (closed || task != request) return;
            snapshot=result.Source; history.Clear();
            SetPlan(result);
            var keep=oldFile==null?null:result.Ranking.FirstOrDefault(f=>f.Item.FullPath==oldFile);
            DiskItem? restore=snapshot.Root;
            if (oldFolder!=null && oldFolder!=snapshot.Root.Name)
            {
                foreach(var name in Path.GetRelativePath(snapshot.Root.Name,oldFolder).Split(Path.DirectorySeparatorChar))
                    restore=restore?.Directories.FirstOrDefault(d=>d.Name==name);
            }
            Navigate(restore??snapshot.Root);
            if (keep!=null && keep.Item.Parent==current) SelectLot(keep.Item);
        }
        catch (OperationCanceledException) { error = T("解析を中止しました","Scan cancelled"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or OverflowException or NotSupportedException)
        {
            error = T("解析できませんでした  /  ", "Scan failed  /  ") + ex.Message;
        }
        finally
        {
            if (!closed && request == task)
            {
                request = null; ShowState();
                if (error != null) { Footer.Foreground = Retro.Amber; Footer.Text = error; }
                if (success != null) Footer.Text = success + "   /   " + Footer.Text;
                Footer.ToolTip = Footer.Text;
            }
        }
    }

    void ShowState()
    {
        UpdateStrip();
        bool busy = request != null;
        bool waiting = snapshot == null && !busy;
        welcome.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        main.Visibility = snapshot == null ? Visibility.Collapsed : Visibility.Visible;
        commands.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
        back.IsEnabled = history.Count > 0;
        up.IsEnabled = snapshot != null && current.Parent != null;
        scan.IsEnabled = !busy;
        reveal.IsEnabled = !opening && !busy && snapshot is { Demo:false };
        refresh.IsEnabled = !busy && snapshot is { Demo:false };
        UpdateBinButton();
        stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (snapshot == null)
        {
            status.Text = T("解析中 …","SCANNING …");
            Footer.Text = T("読み取り専用  /  ローカルのみ", "READ ONLY  /  LOCAL ONLY");
            Footer.ToolTip = Footer.Text; Footer.Foreground = pale;
            return;
        }
        status.Text = busy ? T("解析中 …","SCANNING …") :
            snapshot.Demo ? "DEMO   /   D: DATA   400 GB / 512 GB   78.1%" :
            T("容量解析   /   論理サイズ   ", "DISK MAP   /   LOGICAL   ") + snapshot.Root.Size;
        bool partial = snapshot.Skipped > 0 || snapshot.Limited;
        Footer.Foreground = partial ? Retro.Amber : pale;
        Footer.Text = (snapshot.Limited ? T("上限到達・一部のみ  /  ","LIMIT REACHED · PARTIAL  /  ") : "") +
            (snapshot.Skipped > 0 ? T($"除外 {snapshot.Skipped:N0} 件  /  ", $"{snapshot.Skipped:N0} SKIPPED  /  ") : "") +
            (snapshot.Demo ? T("サンプル  /  ","SAMPLE  /  ") : T("リンク・オフラインは除外  /  ","Links and offline entries excluded  /  ")) +
            (snapshot.Demo ? CityVisible ? T("空の索引・建物・番地から選択  /  ファイル操作は無効","Pick a rank, building or plate · File operations disabled")
                : T("ビル・内周・外周をクリックして中身を表示","Select a tower or ring segment to view its contents") : message);
        Footer.ToolTip = Footer.Text;
    }

    void GoBack()
    {
        if (history.TryPop(out var last)) Navigate(last);
    }
    void GoUp()
    {
        if (snapshot != null && current.Parent != null) SelectFolder(current.Parent);
    }
    void ChangePage(int delta)
    {
        int target = (page+delta)*PageSize;
        if (target<0 || target>=area.Directories.Length) return;
        pagingFolders=lastOrder==Order.Folders && selection.Count>0 &&
            selection.Items.All(f=>f.Parent==area);
        try
        {
            SelectFolder(area.Directories[target]);
            if(pagingFolders && CityVisible) { ClearLotFocus(); HighlightLots(); }
        }
        finally { pagingFolders=false; }
    }
    void SelectFolder(DiskItem item)
    {
        if (current == item || !item.Folder) return;
        history.Push(current);
        Navigate(item);
    }

    void UpdateMotion()
    {
        bool active = motion && !closed && IsVisible && WindowState != WindowState.Minimized;
        city.Motion(active && !CityVisible);
        radar.Motion(active && !CityVisible);
        street.Motion(active && CityVisible);
        effects.Content = motion ? "FX ON" : "FX OFF";
        System.Windows.Automation.AutomationProperties.SetName(effects, effects.Content.ToString()!);
    }

    void Pick(DiskItem item)
    {
        SelectFolder(item);
        lastPick = item;
    }

    // A child selection changes the entire map on the first press. Consume the
    // second press before a different tower can receive it at the same coordinates.
    void SecondPick(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers!=ModifierKeys.None) { firstItem=null; lastPick=null; return; }
        if (CompleteMapClick(e.ClickCount)) e.Handled = true;
    }

    internal bool CompleteMapClick(int clicks)
    {
        // The preview runs before Pick. A first press on water or sky has
        // no Pick handler and must not reuse a previous selection.
        if (clicks == 1) {lastPick=null;firstItem=null;}
        if (clicks==2 && firstItem is { } file)
        {
            firstItem=null;
            if(selection.Count==1 && selection.Contains(file)) RunItem(file,DiskShellMenu.Action.Open);
            return true;
        }
        if (clicks != 2 || lastPick == null || lastPick != current) return false;
        lastPick = null;
        if (reveal.IsEnabled) PendingReveal = Reveal();
        return true;
    }

    void InspectFolder(DiskItem? hovered)
    {
        if (snapshot == null || current == null) return;
        city.Highlight(hovered, current);
        radar.Highlight(hovered, current);
        var target = hovered ?? current;
        string prefix = target.Parent == null ? "" : $"#{target.Rank:00}   ";
        string share = target.Parent == null ? "" : DiskMap.Share(target.Bytes, target.Parent.Bytes);
        scope.Text = hovered == null ? T("範囲  ", "MAP  ") + area.FullPath + "   /   " + area.Size :
            prefix + target.Size + "   /   " + share + "   " + target.FullPath;
        scope.ToolTip = hovered == null ? scope.Text : target.FullPath;
        selectedName.Text = prefix + target.Name + "   " + target.Size;
        selectedName.ToolTip = target.FullPath + "   " + target.Size + "   " + share;
        address.Text = current.FullPath;
        address.ToolTip = current.FullPath;
        amount.Text = current.Size;
    }

    void Navigate(DiskItem item)
    {
        firstItem=null;lastPick = null;
        if(!fromStreet && !pagingFolders) { selection.Clear(); lastOrder=Order.Contents; }
        current = item;
        area = current.Parent ?? current;
        page = Math.Max(0, current.Rank - 1) / PageSize;
        var children = area.Directories.Skip(page*PageSize).Take(PageSize).ToArray();
        int total = Math.Max(1,(area.Directories.Length+PageSize-1)/PageSize);
        pages.Text = $"{page+1} / {total}";
        previous.IsEnabled = page>0; next.IsEnabled = page+1<total;
        path.Text = current.FullPath; path.ToolTip = path.Text;
        path.CaretIndex = path.Text.Length; path.ScrollToEnd();
        counts.Text = T($"中身  /  {item.Children.Count:N0} 件", $"CONTENTS  /  {item.Children.Count:N0}");
        syncing=true;
        try { listing.ItemsSource = item.Children; listing.SelectedIndex = -1; }
        finally { syncing=false; }
        if (item.Children.Count > 0) listing.ScrollIntoView(item.Children[0]);
        empty.Visibility = children.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        tree.Children.Clear(); legend.Children.Clear();

        Button Entry(DiskItem node, string prefix, Brush color)
        {
            bool active = node == current;
            var row = Retro.Button(node.Name,node.FullPath,() => FolderGesture(node));
            AttachActions(row,node);
            row.Margin = new Thickness(3,1,3,1); row.MinHeight = 25; row.Padding = new Thickness(2);
            row.Background = active ? Retro.Cyan : navy;
            row.BorderBrush = active ? Brushes.White : navy;
            row.Tag = node;
            var dock = new DockPanel();
            dock.SetBinding(WidthProperty,new System.Windows.Data.Binding(nameof(ActualWidth))
                { Source = row, Converter = new InsetWidth() });
            Brush text = active ? navy : color;
            var check = Line("✓",active?navy:markedBorder,13);
            check.Margin=new Thickness(1);check.Visibility=Visibility.Collapsed;
            dock.Children.Add(check);
            var size = Line(node.Size, text);
            size.Margin = new Thickness(3,0,0,0);
            DockPanel.SetDock(size,Dock.Right); dock.Children.Add(size);
            var name = Line(prefix+node.Name,text,13); name.Margin = new Thickness(1);
            dock.Children.Add(name); row.Content = dock;
            return row;
        }
        tree.Children.Add(Entry(area,"− ",Retro.Amber));
        for (int i = 0; i < children.Length; i++)
        {
            tree.Children.Add(Entry(children[i]," ├ ",Retro.Text));
            legend.Children.Add(Entry(children[i],$"{children[i].Rank:00} ",DiskMap.ColorFor(i)));
        }
        city.Draw(children,current,area);
        radar.Draw(children,current,area);
        InspectFolder(null);
        RefreshCity();RefreshMarks();
    }

    // The shared Retro button centers content instead of stretching it.
    sealed class InsetWidth : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) => Math.Max(0,(double)value-14);
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }
}
