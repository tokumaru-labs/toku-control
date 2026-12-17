using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TokuControl;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        if (args.Contains("--radar-self-test") || args.Contains("--radar-live-check")) return SecurityRadarChecks.RunCli(args, args.Contains("--radar-live-check"));
        if (args.Contains("--self-test")) return Checks.Run(args);
        if (args.Contains("--monitor-self-test")) return MonitorChecks.Run(args);
        if (args.Contains("--globe-self-test")) return GlobeChecks.Run(args);
        bool preview = args.Contains("--preview");
        string? Option(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var languageCheck = Option("--language-check-dir");
        if (languageCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var crtCheck = Option("--crt-check-dir");
        if (crtCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var layoutCheck = Option("--layout-check-dir");
        if (layoutCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var gallery = Option("--gallery-dir");
        if (gallery != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var updateCheck = Option("--update-check-dir");
        if (updateCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var radarCheck = Option("--radar-check-dir");
        if (radarCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var intelCheck = Option("--intel-check-dir") ?? Option("--intel-live-check-dir");
        if (intelCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var clockCheck = Option("--clock-check-dir");
        if (clockCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var deckCheck = Option("--file-deck-check-dir");
        if (deckCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var diskCheck = Option("--disk-deck-check-dir");
        if (diskCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var monitorCheck = Option("--monitor-check-dir");
        if (monitorCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        Retro.Install(app);
        var data = Option("--data-dir") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TokumaruLabs", "TokuControl");
        var clockTime = clockCheck == null ? null : new RestCheckTime();
        var store = new SettingsStore(clockCheck == null ? data : Path.Combine(data, "clock-check-" + Guid.NewGuid().ToString("N")));
        var profile = store.Load();
        UiLang.Initialize(profile.Language);
        if (diskCheck != null || args.Contains("--disk-deck-demo"))
        {
            var disk = new DiskDeckWindow(profile, preview || args.Contains("--disk-deck-demo"));
            if (diskCheck != null) disk.Loaded += async (_, _) => await disk.Check(diskCheck);
            return app.Run(disk);
        }
        var main = new ConsoleWindow(store, profile, preview, monitorCheck == null && clockCheck == null && intelCheck == null && !args.Any(arg => arg is "--capture-dir" or "--module-check-dir" or "--crt-check-dir" or "--layout-check-dir" or "--gallery-dir" or "--update-check-dir" or "--radar-check-dir"), clockTime);
        app.MainWindow = main;
        if (languageCheck != null) main.Loaded += async (_, _) => await main.CheckLanguage(languageCheck);
        else if (deckCheck != null) main.Loaded += async (_, _) => await main.CheckFileDeck(deckCheck);
        else if (args.Contains("--disk-deck")) main.Loaded += (_, _) => main.OpenDiskDeck();
        else if (args.Contains("--file-deck")) main.Loaded += (_, _) => main.OpenFileDeck();
        if (clockCheck != null) main.Loaded += async (_, _) => await main.CheckRestClock(clockCheck, clockTime!);
        if (monitorCheck != null) main.Loaded += async (_, _) => await main.CheckMonitors(monitorCheck, args.Contains("--terminal-smoke"));
        var qa = Option("--capture-dir");
        if (qa != null) main.Loaded += async (_, _) => await main.CaptureChecks(qa);
        var moduleCheck = Option("--module-check-dir");
        if (moduleCheck != null) main.Loaded += async (_, _) => await main.ModuleChecks(moduleCheck);
        if (crtCheck != null) main.Loaded += async (_, _) => await main.CrtChecks(crtCheck);
        if (layoutCheck != null) main.Loaded += async (_, _) => await main.LayoutChecks(layoutCheck);
        if (gallery != null) main.Loaded += async (_, _) => await main.CaptureGallery(gallery);
        if (updateCheck != null) main.Loaded += async (_, _) => await main.CaptureUpdateChecks(updateCheck);
        if (radarCheck != null) main.Loaded += async (_, _) => await main.CaptureRadarChecks(radarCheck);
        if (intelCheck != null) main.Loaded += async (_, _) => await main.CaptureIntelChecks(intelCheck, args.Contains("--intel-live-check-dir"));
        else if (args.Contains("--open-intel")) main.Loaded += (_, _) => main.OpenIntel();
        int result = app.Run(main);
        if (main.Relaunch && result == 0)
        {
            try
            {
                var path = Environment.ProcessPath ?? throw new InvalidOperationException();
                using var child = Process.Start(UiLang.RestartInfo(path, store.DirectoryPath, preview));
                if (child == null) throw new InvalidOperationException();
            }
            catch (Exception)
            {
                MessageBox.Show(UiLang.T("言語を保存しました。Toku Control を手動で開き直してください。",
                    "Language saved. Please reopen Toku Control manually."), "TOKU CONTROL", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }
        return result;
    }
}

public sealed partial class ConsoleWindow : RetroWindow
{
    readonly SettingsStore store;
    readonly Settings settings;
    readonly bool preview;
    QuickLauncher launcher = new();
    readonly IAudioBackend audio;
    readonly IOutputRoutes routes;
    readonly OutputSwitcher outputSwitcher;
    PlaybackOutput[] outputs = [];
    readonly SystemProbe system = new();
    readonly RingLog logs = new();
    readonly Dictionary<string, RetroWindow> modules = new();
    readonly List<(string Key, string Label, Button Button)> moduleButtons = [];
    WindowGroupDrag? groupDrag;
    readonly Dictionary<string, Border> panels = new();
    readonly Dictionary<string, Button> nav = new();
    readonly List<Button> audioButtons = new();
    readonly DispatcherTimer slowTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer audioTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer peakTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly DispatcherTimer crtSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly Dictionary<string, (Slider Slider, TextBlock Value, Func<double> Read, double Maximum)> crtControls = new();
    TextBlock? crtStateLabel;
    bool syncingCrtControls;
    readonly Grid board = new();
    readonly MonitorDeck monitorDeck;
    readonly ScrollViewer boardScroll;
    bool monitorCloseReady, monitorClosing;
    readonly TextBlock topTime = Retro.Label("", Retro.Green, 11);
    readonly TextBlock audioValue = Retro.Label("---%", Retro.Green, 24);
    readonly TextBlock audioStatus = Retro.Label("READING DEFAULT OUTPUT", Retro.Dim, 10);
    readonly TextBlock driveStatus = Retro.Label("SCANNING", Retro.Amber, 10);
    readonly TextBlock cpuValue = Retro.Label("N/A", Retro.Cyan, 11), ramValue = Retro.Label("N/A", Retro.Cyan, 11), diskValue = Retro.Label("N/A", Retro.Amber, 11);
    readonly HistoryGraph cpuGraph = new(), ramGraph = new() { Color = Retro.Cyan }, diskGraph = new() { Color = Retro.Amber };
    readonly LedMeter volumeLed = new() { Vertical = true, Width = 26, Height = 83 };
    readonly LedMeter leftPeak = new() { Width = 346, Height = 14 }, rightPeak = new() { Width = 346, Height = 14 };
    readonly TextBlock peakStatus = Retro.Label("PEAK / PRE-FADER", Retro.Dim, 10);
    readonly TextBlock leftPeakLabel = Retro.Label("L", Retro.Cyan);
    StackPanel? rightPeakRow;
    readonly Slider volumeSlider = new() { Width = 49, Height = 98, Style = (Style)Application.Current.Resources["VolumeStyle"] };
    readonly TextBox logView = new() { IsReadOnly = true, Background = Retro.Background, Foreground = Retro.Green, BorderThickness = new Thickness(0), FontSize = 11, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(5) };
    readonly ComboBox driveSelect = new() { MinWidth = 205, Height = 26, Margin = new Thickness(3), Foreground = Retro.Text };
    readonly ComboBox outputSelect = new() { Height = 24, Margin = new Thickness(3, 0, 3, 0), DisplayMemberPath = "Name", FontSize = 10, HorizontalAlignment = HorizontalAlignment.Stretch, ClipToBounds = true };
    readonly TextBlock outputName = Retro.Label("OUTPUT / READING", Retro.Cyan, 10);
    Button setOutput = null!, scanOutputs = null!;
    Button eject = null!, closeDrive = null!, mute = null!, raw = null!, pause = null!;
    AudioState state = new(false, 0, false, "");
    SegmentClock? clock;
    TextBlock? clockDate;
    readonly HackerRest rest;
    bool updatingVolume, logPaused, shuttingDown, driveBusy, outputBusy, closeAfterSwitch;
    DateTime lastVolumeChange;
    bool volumePending;
    string section = "local";
    public long PeakSamples { get; private set; }
    public long SystemSamples { get; private set; }

    public ConsoleWindow(SettingsStore store, Settings profile, bool preview, bool enableUpdates = true, TimeProvider? timerTime = null) : base("main", "TOKU CONTROL v" + GithubUpdates.AppVersion + " -- LOCAL SYSTEM CONSOLE --", 1080, 740, true)
    {
        this.store = store; this.preview = preview; settings = profile;
        if (!SystemParameters.HighContrast)
            Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("/TokuControl;component/Assets/ConsoleScrollBars.xaml", UriKind.Relative)
            });
        rest = new HackerRest(new HackerJournal(Path.Combine(store.DirectoryPath, preview ? "nemumaru-preview" : "nemumaru")), timerTime ?? TimeProvider.System);
        rest.Load();
        InitializeUpdates(enableUpdates);
        routes = preview ? new PreviewOutputRoutes() : new WindowsOutputRoutes();
        outputSwitcher = new(routes);
        audio = preview ? new PreviewAudio((PreviewOutputRoutes)routes) : new CoreAudio();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var headerGrid = new Grid { Margin = new Thickness(9, 5, 9, 6) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition()); headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(188) });
        var head = Retro.Col(Retro.Label("HOST: [ LOCAL ]   SCOPE: THIS PC   MODE: STANDBY", Retro.Text, 11), Retro.Label("OS: WINDOWS    PORT: -- / NOT USED    SESSION: 1", Retro.Dim, 11));
        foreach (TextBlock line in head.Children)
        {
            line.TextWrapping = TextWrapping.NoWrap;
            line.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        headerGrid.Children.Add(head);
        var help = Retro.Row(LanguageButton(), QuickGuideWindow.Entry(this, QuickGuideWindow.Topic.Radar),
            Retro.Button(UiLang.T("このアプリについて", "About"), UiLang.T("開発元と公式サイトを表示", "Developer and official site"), () => AboutWindow.Open(this, preview)));
        Grid.SetColumn(help, 1); headerGrid.Children.Add(help);
        Grid.SetColumn(topTime, 2); headerGrid.Children.Add(topTime);
        DockPanel.SetDock(headerGrid, Dock.Top); Layout.Children.Add(headerGrid);
        if (preview)
        {
            var notice = Retro.Label(UiLang.T("プレビュー  /  音量とモニターは模擬データ", "PREVIEW / SIMULATED AUDIO & MONITORS"), Retro.Amber, 12);
            DockPanel.SetDock(notice, Dock.Top); Layout.Children.Add(notice);
        }
        var logPanel = BuildLog(); DockPanel.SetDock(logPanel, Dock.Bottom); Layout.Children.Add(logPanel);
        var middle = new Grid { Margin = new Thickness(5, 0, 5, 2) };
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(157) }); middle.ColumnDefinitions.Add(new ColumnDefinition());
        middle.Children.Add(BuildNavigation());
        board.ColumnDefinitions.Add(new ColumnDefinition()); board.ColumnDefinitions.Add(new ColumnDefinition()); board.ColumnDefinitions.Add(new ColumnDefinition());
        board.RowDefinitions.Add(new RowDefinition { Height = new GridLength(242) }); board.RowDefinitions.Add(new RowDefinition { Height = new GridLength(203) });
        board.MinWidth = 810;
        board.Width = 810;
        AddPanel("devices", UiLang.T("ドライブ操作  /  DRIVE", "DRIVE CONTROL"), BuildDrive(), 0, 0);
        AddPanel("audio", UiLang.T("音量・出力  /  AUDIO", "AUDIO CONTROL"), BuildAudio(), 0, 1);
        AddPanel("tools", UiLang.T("表示ツール  /  TOOLS", "LOCAL TOOLS"), BuildTools(), 0, 2);
        AddPanel("system", UiLang.T("システム情報  /  SYSTEM PULSE", "SYSTEM PULSE"), BuildSystem(), 1, 0);
        AddPanel("launcher", UiLang.T("ランチャー  /  QUICK LAUNCH", "QUICK LAUNCH"), BuildLaunch(), 1, 1);
        AddPanel("modules", UiLang.T("小窓の操作  /  MODULES", "MODULE CONTROL"), BuildModules(), 1, 2);
        board.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        monitorDeck = new(settings, preview, Save, store.DirectoryPath);
        Grid.SetRow(monitorDeck, 2); Grid.SetColumnSpan(monitorDeck, 3); board.Children.Add(monitorDeck);
        var scroll = new ScrollViewer { Content = board, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (!SystemParameters.HighContrast) scroll.SetResourceReference(StyleProperty, "ConsoleViewport");
        boardScroll = scroll;
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.ViewportWidthChange != 0) board.Width = Math.Max(board.MinWidth, scroll.ViewportWidth);
        };
        Grid.SetColumn(scroll, 1); middle.Children.Add(scroll); Layout.Children.Add(middle);
        Footer.Text = UiLang.T("準備完了   ローカル動作                     CRT オン / 効果音 オフ", "READY.     LOCAL ONLY                        CRT: ON / SOUND: OFF");
        AddHandler(Mouse.MouseEnterEvent, new MouseEventHandler((_, e) => Hint(e.OriginalSource as DependencyObject)), true);
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => Hint(e.NewFocus as DependencyObject)), true);
        ApplyAll();
        SourceInitialized += (_, _) => groupDrag = new(this, () => modules.Values, (moved, success) =>
        {
            settings.Windows["main"] = WindowPlacement.Read(this);
            foreach (var window in moved) settings.Windows[window.Key] = WindowPlacement.Read(window);
            Save();
            if (!success) { Footer.Text = "WINDOW MOVE INCOMPLETE / USE SHOW ALL"; Log("WARN", "some modules could not follow the console"); }
        });
        Loaded += (_, _) =>
        {
            settings.Windows.TryGetValue("main", out var pos); WindowPlacement.Place(this, pos);
            bool newLayout = pos == null && !settings.Windows.ContainsKey("clock") && !settings.Windows.ContainsKey("meter");
            if (pos != null)
            {
                var actual = WindowPlacement.NativeBounds(this);
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                foreach (var key in new[] { "clock", "meter", "crt" })
                    if (settings.Windows.TryGetValue(key, out var prior))
                        settings.Windows[key] = ModuleLayout.Restore(pos, prior, actual, scale);
                settings.Windows["main"] = WindowPlacement.Read(this);
            }
            Log("LOCAL", preview ? "preview console ready; OS writes disabled" : "console ready / local services only");
            if (store.Warning != null) Log("WARN", store.Warning);
            ScanOutputs(); SyncAudio(); ScanDrives(); Tick(); slowTimer.Start(); audioTimer.Start(); peakTimer.Start();
            _ = RefreshSystemInfoAsync();
            ShowModule("clock", false); ShowModule("meter", false);
            if (newLayout && WindowPlacement.Tile(this, [modules["clock"], modules["meter"]]))
                SavePositions();
        };
        slowTimer.Tick += (_, _) => Tick(); audioTimer.Tick += (_, _) => { if (AudioVisible()) SyncAudio(); };
        peakTimer.Tick += (_, _) => UpdatePeaks();
        StateChanged += (_, _) => monitorDeck.SetActive(WindowState != WindowState.Minimized);
        crtSaveTimer.Tick += (_, _) => CommitCrtChanges();
        Closing += async (_, e) =>
        {
            if (fileDeck?.Busy == true) { e.Cancel = true; Footer.Text = "WAIT / FILE DECK BUSY"; fileDeck.Activate(); return; }
            if (outputBusy) { e.Cancel = true; closeAfterSwitch = true; Footer.Text = "WAIT / FINISHING OUTPUT SWITCH"; return; }
            if (shuttingDown) return;
            if (!monitorCloseReady)
            {
                e.Cancel = true;
                if (monitorClosing || !monitorDeck.ConfirmTerminalStop()) return;
                if (!rest.PrepareToExit() && MessageBox.Show(this,
                    UiLang.T("完了した休憩を保存できません。未保存のまま終了しますか？\n「いいえ」で時計に戻り、再保存できます。", "The completed break could not be saved. Exit without saving?\nChoose No to return to the clock and retry."),
                    UiLang.T("ねむまる / 未保存の休憩", "Nemumaru / Unsaved break"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                { ShowModule("clock"); Tick(); return; }
                Relaunch = languageRestartRequested;
                monitorClosing = true; IsEnabled = false;
                await monitorDeck.DisposeAsync();
                monitorCloseReady = true; monitorClosing = false;
                _ = Dispatcher.BeginInvoke(Close); return;
            }
            shuttingDown = true;
            groupDrag?.Dispose(); groupDrag = null;
            slowTimer.Stop(); audioTimer.Stop(); peakTimer.Stop(); crtSaveTimer.Stop();
            settings.Windows["main"] = WindowPlacement.Read(this);
            foreach (var window in modules.Values.ToArray()) window.Close();
            radarWindow?.Close();
            intelWindow?.Close();
            diskDeck?.Close();
            fileDeck?.Close();
            audio.Dispose(); routes.Dispose(); var error = store.Save(settings);
            if (error != null) MessageBox.Show(error + "\n" + store.FilePath, "TOKU CONTROL", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
    }

    void Hint(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is FrameworkElement fe && fe.ToolTip is string hint) { Footer.Text = hint; return; }
            element = element is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : (element as FrameworkContentElement)?.Parent;
        }
    }
    void AddPanel(string key, string name, UIElement content, int row, int col)
    {
        var panel = Retro.Box(name, content); Grid.SetRow(panel, row); Grid.SetColumn(panel, col); board.Children.Add(panel); panels.Add(key, panel);
    }
    static Button CommandButton(string command, string hint, Action action)
    {
        var button = Retro.Button(UiLang.Caption(command), hint, action);
        AutomationProperties.SetAutomationId(button, command);
        return button;
    }

    Border BuildNavigation()
    {
        var p = new StackPanel { Margin = new Thickness(4) };
        foreach (var (key, name) in new[] { ("local", "local options"), ("devices", "devices"), ("audio", "audio"), ("clock", "clock module"), ("system", "system pulse"), ("monitors", "monitor deck"), ("files", "file deck"), ("disk", "disk deck"), ("security", "security radar"), ("intel", "intel stream"), ("launcher", "launcher"), ("modules", "modules"), ("tools", "local tools"), ("settings", "CRT settings"), ("updates", "updates") })
        {
            var b = key switch
            {
                "clock" => ModuleButton("clock", "+ " + name),
                "settings" => ModuleButton("crt", "+ " + name),
                _ => CommandButton("+ " + name, key == "modules" ? UiLang.T("モジュール操作を表示／もう一度でメイン画面に戻る", "Open modules or click again to return home") : UiLang.En ? "Open " + name : UiLang.Caption("+ " + name)[2..] + "を表示", () => SelectSection(key))
            };
            b.FontSize = 11; b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 1, 0, 1); b.BorderThickness = new Thickness(0); b.Height = 26;
            nav.Add(key, b); p.Children.Add(b);
        }
        p.Children.Add(Retro.Label("──────────────", Retro.Dim, 10));
        p.Children.Add(Retro.Label(UiLang.T("[ ローカル ]\n利用状況の送信なし\n\n更新は任意", "[ LOCAL BUS ]\nNO TELEMETRY\n\nUPDATES / OPTIONAL"), Retro.Dim, 9));
        nav["local"].Background = Retro.Title;
        return new Border { BorderBrush = Retro.Border, BorderThickness = new Thickness(1), Margin = new Thickness(4), Child = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
    }
    void SelectSection(string key)
    {
        if (key == "monitors") { SelectSection("local"); monitorDeck.BringIntoView(); return; }
        if (key == "files") { OpenFileDeck(); return; }
        if (key == "disk") { OpenDiskDeck(); return; }
        if (key == "security") { ShowSecurityRadar(); return; }
        if (key == "intel") { ShowIntelStream(); return; }
        if (key == "updates") { ShowUpdates(); return; }
        if (key == "modules" && section == key) key = "local";
        section = key;
        monitorDeck.Visibility = key == "local" ? Visibility.Visible : Visibility.Collapsed;
        if (key == "local") boardScroll.ScrollToTop();
        foreach (var entry in nav) entry.Value.Background = entry.Key == key ? Retro.Title : Retro.Background;
        foreach (var entry in panels)
        {
            Grid.SetRowSpan(entry.Value, 1);
            entry.Value.Visibility = key == "local" || entry.Key == key ? Visibility.Visible : Visibility.Collapsed;
            if (key != "local" && entry.Key == key) { Grid.SetRow(entry.Value, 0); Grid.SetColumn(entry.Value, 0); Grid.SetColumnSpan(entry.Value, 2); }
            else
            {
                int index = panels.Keys.ToList().IndexOf(entry.Key); Grid.SetRow(entry.Value, index / 3); Grid.SetColumn(entry.Value, index % 3); Grid.SetColumnSpan(entry.Value, 1);
            }
        }
        if (key == "system") { Grid.SetColumnSpan(panels["system"], 3); Grid.SetRowSpan(panels["system"], 2); }
        SetSystemExpanded(key == "system");
        if (key == "system" && (machineSnapshot == null || DateTime.Now - machineSnapshot.CapturedAt > TimeSpan.FromSeconds(30))) _ = RefreshSystemInfoAsync();
        Footer.Text = key.ToUpperInvariant() + " / LOCAL VIEW";
    }
    UIElement BuildDrive()
    {
        eject = CommandButton("EJECT", UiLang.T("選択した光学ドライブのトレイを開く", "Open the selected optical drive tray"), () => _ = DriveCommand(true));
        closeDrive = CommandButton("CLOSE", UiLang.T("対応ドライブに閉じるコマンドを送る（機種依存）", "Close the drive tray if supported"), () => _ = DriveCommand(false));
        return Retro.Col(Retro.Label(UiLang.T("光学ドライブ", "OPTICAL DEVICE / LOCAL"), Retro.Dim, 10), driveSelect,
            Retro.Row(eject, closeDrive, CommandButton("SCAN", UiLang.T("光学ドライブを再検出", "Rescan optical drives"), ScanDrives)), driveStatus,
            Retro.Label(UiLang.T("メディア状態  未取得\n自動で閉じる  オフ\n実行権限      ユーザー", "MEDIA STATE : NOT QUERIED\nAUTO CLOSE  : OFF\nACCESS      : USER"), Retro.Dim, 10),
            Retro.Label(UiLang.T("[ i ] CD・DVD ドライブ専用", "[ i ] CD / DVD DEVICES ONLY"), Retro.Cyan, 10));
    }
    UIElement BuildAudio()
    {
        volumeSlider.ToolTip = UiLang.T("既定の再生音量。ドラッグ／矢印・ホイール1%、UP/DOWN 2%", "Master volume. Drag or use arrows/wheel (1%) and UP/DOWN (2%)"); AutomationProperties.SetName(volumeSlider, UiLang.T("マスター音量", "Master volume"));
        var fader = new Grid { Width = 63, Height = 100, Margin = new Thickness(6, 0, 5, 0) }; fader.Children.Add(volumeLed); fader.Children.Add(volumeSlider);
        mute = AudioButton("MUTE", UiLang.T("音量を保持してミュートを切り替える", "Toggle mute without changing volume"), ToggleMute);
        volumeSlider.ValueChanged += (_, _) => { if (!updatingVolume && state.Available) SetVolume((float)volumeSlider.Value / 100); };
        volumeSlider.PreviewMouseWheel += (_, e) => { if (state.Available) SetVolume(state.Volume + Math.Sign(e.Delta) * .01f); e.Handled = true; };
        volumeSlider.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Right or System.Windows.Input.Key.Down or System.Windows.Input.Key.Left)
            { SetVolume(state.Volume + (e.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Right ? .01f : -.01f)); e.Handled = true; }
        };
        var right = Retro.Col(Retro.Row(Retro.Label(UiLang.T("全体", "MASTER"), Retro.Text, 10), audioValue),
            Retro.Row(AudioButton("UP", UiLang.T("音量を2ポイント上げる", "Raise volume by 2 points"), () => SetVolume(state.Volume + .02f)), AudioButton("DOWN", UiLang.T("音量を2ポイント下げる", "Lower volume by 2 points"), () => SetVolume(state.Volume - .02f))),
            Retro.Row(mute, ModuleButton("meter", "METER")));
        outputName.TextTrimming = TextTrimming.CharacterEllipsis; outputName.TextWrapping = TextWrapping.NoWrap;
        outputSelect.ToolTip = UiLang.T("出力を選び「出力を切替」で確定。選ぶだけでは切り替えません", "Choose an output, then click SET OUTPUT to switch");
        AutomationProperties.SetName(outputSelect, UiLang.T("再生デバイス", "Playback output"));
        setOutput = CommandButton("SET OUTPUT", UiLang.T("通常再生の既定出力（Console / Multimedia）を切り替えます。通話用と音量は保持", "Change default playback for Console and Multimedia. Keep call output and volume"), () => _ = SwitchOutput());
        scanOutputs = CommandButton("SCAN", UiLang.T("使用可能な再生出力を再検出", "Rescan playback devices"), ScanOutputs);
        return Retro.Col(Retro.Row(fader, right), audioStatus, outputName, outputSelect, Retro.Row(setOutput, scanOutputs));
    }
    UIElement BuildTools()
    {
        raw = Retro.Button("RAW / CRT", UiLang.T("CRTの質感をON/OFF", "Toggle CRT effects"), () => { settings.Crt = !settings.Crt; ApplyAll(); Save(); Log("OK", settings.Crt ? "CRT enabled" : "RAW display / CRT disabled"); });
        var p = Retro.Col(Retro.Row(raw, CommandButton("DIM", UiLang.T("このアプリの発光を弱める", "Dim the glow in this app"), () => { settings.Bloom = .06; ApplyAll(); Save(); Log("OK", "phosphor dimmed"); })),
            Retro.Row(ModuleButton("crt", "CRT SET"), CommandButton("RESTORE", UiLang.T("アプリのCRT設定だけ初期値へ戻す", "Reset only the CRT settings"), RestoreCrt)),
            Retro.Row(CommandButton("RECALL", UiLang.T("全小窓を呼び戻して右側に縦積み", "Bring back all modules and stack them on the right"), () => Arrange(true)), CommandButton("GRID", UiLang.T("右側で幅と上下端をそろえて縦に整列", "Align and stack modules on the right"), () => Arrange(true))),
            Retro.Label(UiLang.T("ピクセル単位で描画\nエフェクトはアプリ内のみ\n効果音  オフ", "RENDER  / PIXEL ALIGNED\nFX BUS  / WINDOW ONLY\nSOUND   / OFF"), Retro.Dim, 10), Retro.Label(UiLang.T("[■] 操作可能", "[■] LOCAL CONTROL READY"), Retro.Green, 10));
        return p;
    }
    UIElement BuildLaunch()
    {
        var p = Retro.Col();
        // The Japanese Explorer caption is wider than the two English deck names.
        var folders = new Grid();
        foreach (int weight in new[] { 4, 3, 3 })
            folders.ColumnDefinitions.Add(new() { Width = new GridLength(weight, GridUnitType.Star) });
        folders.Children.Add(LaunchButton("EXPLORER", UiLang.T("エクスプローラーを起動", "Open File Explorer")));
        var files = Retro.Button("FILE DECK", UiLang.T("内蔵ファイラーを開く / 表示中なら前面へ", "Open or focus FILE DECK"), OpenFileDeck);
        files.Foreground = Retro.Cyan;
        Grid.SetColumn(files, 1);
        folders.Children.Add(files);
        var disk = Retro.Button("DISK DECK", UiLang.T("容量解析を開く / 表示中なら前面へ", "Open or focus the disk map"), () => OpenDiskDeck());
        disk.Foreground = Retro.Green;
        Grid.SetColumn(disk, 2);
        folders.Children.Add(disk);
        var windowsTools = new UniformGrid { Columns = 2 };
        foreach (var (target, hint) in new[]
        {
            ("NOTEPAD", UiLang.T("メモ帳を開く", "Open Notepad")),
            ("CALC", UiLang.T("電卓を開く", "Open Calculator")),
            ("TASK MANAGER", UiLang.T("タスク マネージャーを開く", "Open Task Manager")),
            ("CONTROL PANEL", UiLang.T("従来のコントロール パネルを、すべての項目の一覧で開く", "Show all items in the classic Control Panel")),
            ("TASK SCHEDULER", UiLang.T("Windowsのタスク スケジューラを開く", "Open Windows Task Scheduler")),
            ("STARTUP APPS", UiLang.T("Windows設定の「アプリ > スタートアップ」を開く", "Open Startup Apps in Windows Settings")),
            ("COMMAND PROMPT", UiLang.T("コマンド プロンプトを開く", "Open Command Prompt")),
            ("POWERSHELL", UiLang.T("Windows PowerShellを開く（Windows標準搭載版）", "Open Windows PowerShell"))
        })
        {
            windowsTools.Children.Add(LaunchButton(target, hint));
        }
        foreach (Button button in folders.Children.Cast<Button>().Concat(windowsTools.Children.Cast<Button>()))
        {
            button.FontSize = 11;
            button.Margin = new Thickness(3, 1, 3, 1);
            if (folders.Children.Contains(button))
            {
                button.Margin = new Thickness(1);
                button.Padding = new Thickness(1,3,1,3);
            }
        }
        p.Children.Add(folders);
        p.Children.Add(windowsTools);
        var hintLabel = Retro.Label(UiLang.T("右クリックで管理者メニュー", "RIGHT-CLICK / ADMIN OPTIONS"), Retro.Dim, 9);
        hintLabel.Margin = new Thickness(3, 1, 3, 0);
        p.Children.Add(hintLabel); return p;
    }
    Button LaunchButton(string target, string hint)
    {
        bool supportsAdmin = QuickLauncher.SupportsAdmin(target);
        var button = CommandButton(target, hint + (supportsAdmin ? UiLang.T("。右クリック / Shift+F10 → 管理者として実行（UAC）", ". Right-click or Shift+F10 to run as administrator (UAC)") : ""), () => Launch(target));
        if (supportsAdmin)
        {
            var menu = new ContextMenu();
            var open = new MenuItem { Header = UiLang.T("開く / Open", "Open") };
            open.Click += (_, _) => Launch(target);
            var admin = new MenuItem { Header = UiLang.T("管理者として実行 / Run as administrator", "Run as administrator"), ToolTip = UiLang.T("WindowsのUAC確認後、選択したツールを管理者として起動", "Run as administrator after Windows prompts for permission") };
            admin.Click += (_, _) => Launch(target, true);
            menu.Items.Add(open); menu.Items.Add(admin);
            button.ContextMenu = menu;
        }
        return button;
    }
    UIElement BuildModules() => Retro.Col(
        Retro.Row(ModuleButton("clock", "SHOW CLOCK"), CommandButton("PIN ALL", UiLang.T("自分の小窓だけ最前面固定", "Keep this app's modules on top"), () => { foreach (var w in modules.Values) w.Topmost = true; SavePositions(); Log("OK", "modules pinned"); })),
        Retro.Row(ModuleButton("meter", "SPAWN METER"), CommandButton("UNPIN", UiLang.T("小窓の最前面固定を解除", "Unpin the modules"), () => { foreach (var w in modules.Values) w.Topmost = false; SavePositions(); Log("OK", "modules unpinned"); })),
        Retro.Row(CommandButton("SHOW ALL", UiLang.T("3つの小窓を右側に縦積みして表示", "Stack all three modules on the right"), () => Arrange(true)), CommandButton("HIDE ALL", UiLang.T("小窓を非表示（再表示可能）", "Hide all modules. You can show them again"), () => { foreach (var w in modules.Values) w.Hide(); Log("OK", "modules hidden"); })),
        Retro.Row(CommandButton("RECALL", UiLang.T("全小窓を呼び戻して右側に縦積み", "Bring back all modules and stack them on the right"), () => Arrange(true)), CommandButton("GRID", UiLang.T("右側で幅と上下端をそろえて縦に整列", "Align and stack modules on the right"), () => Arrange(true))),
        Retro.Label(UiLang.T("時計・メーター・CRT\nP 固定    x 閉じる", "CLOCK / AUDIO / CRT\nP = PIN     x = CLOSE"), Retro.Dim, 9));
    Border BuildLog()
    {
        var g = new Grid { Height = 126 }; g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        AutomationProperties.SetName(logView, UiLang.T("操作ログ", "Event log")); g.Children.Add(logView);
        pause = CommandButton("PAUSE", UiLang.T("ログの自動追従だけ停止。収集は続く", "Pause scrolling while continuing to log events"), () => { logPaused = !logPaused; pause.Content = UiLang.Caption(logPaused ? "FOLLOW" : "PAUSE"); AutomationProperties.SetName(pause, (string)pause.Content); if (!logPaused) logView.ScrollToEnd(); });
        var p = Retro.Col(CommandButton("CLEAR", UiLang.T("画面内のログだけ消去", "Clear only the log in this window"), () => { logs.Clear(); RefreshLog(); }), CommandButton("SAVE", UiLang.T("選択した場所へログを保存", "Save the log to a chosen location"), SaveLog), pause);
        Grid.SetColumn(p, 1); g.Children.Add(p); return Retro.Box(UiLang.T("操作ログ  /  EVENT LOG", "EVENT LOG / LOCAL OPERATIONS"), g);
    }
    void Launch(string target, bool administrator = false)
    {
        var result = launcher.Launch(target, preview, administrator);
        Log(result.Level, result.Message);
    }
    void ScanDrives()
    {
        if (driveBusy) return;
        try
        {
            var drives = preview ? Array.Empty<string>() : OpticalDrives.Scan();
            var old = driveSelect.SelectedItem as string; driveSelect.ItemsSource = drives;
            driveSelect.SelectedItem = old != null && drives.Contains(old) ? old : drives.FirstOrDefault();
            eject.IsEnabled = closeDrive.IsEnabled = drives.Length > 0;
            driveSelect.IsEnabled = drives.Length > 0;
            driveStatus.Text = preview ? UiLang.T("プレビュー・ドライブ未接続", "PREVIEW / DRIVE DISCONNECTED") : drives.Length == 0 ? UiLang.T("光学ドライブなし", "NO OPTICAL DRIVE") : UiLang.T("準備完了・トレイ状態は不明", "READY / TRAY STATE UNKNOWN");
            Log("INFO", preview ? "preview / optical commands disabled" : drives.Length == 0 ? "no optical drive detected" : $"{drives.Length} optical device(s) detected");
        }
        catch (Exception ex) { eject.IsEnabled = closeDrive.IsEnabled = false; driveStatus.Text = "UNAVAILABLE"; Log("ERROR", "drive scan / " + ex.GetType().Name); }
    }
    async Task DriveCommand(bool open)
    {
        if (preview || driveBusy || driveSelect.SelectedItem is not string root) return;
        driveBusy = true; eject.IsEnabled = closeDrive.IsEnabled = driveSelect.IsEnabled = false; driveStatus.Text = UiLang.T("ドライブ操作中", "BUSY / COMMAND IN PROGRESS");
        var result = await OpticalDrives.Command(root, open);
        if (shuttingDown) return;
        driveStatus.Text = result; Log(result.StartsWith("COMMAND ACCEPTED") ? "INFO" : "WARN", root + " " + (open ? "EJECT" : "CLOSE") + " / " + result);
        driveBusy = false; eject.IsEnabled = closeDrive.IsEnabled = driveSelect.IsEnabled = true;
    }
    bool MainVisible() => IsVisible && WindowState != WindowState.Minimized;
    void ScanOutputs()
    {
        if (outputBusy) return;
        try
        {
            var selected = (outputSelect.SelectedItem as PlaybackOutput)?.Id;
            outputs = routes.List(); outputSelect.ItemsSource = outputs;
            string current; try { current = routes.Default(1); } catch { current = ""; }
            outputSelect.SelectedItem = outputs.FirstOrDefault(x => x.Id == selected) ?? outputs.FirstOrDefault(x => x.Id == current) ?? outputs.FirstOrDefault();
            outputSelect.IsEnabled = setOutput.IsEnabled = outputs.Length > 0;
            UpdateOutputName(current);
        }
        catch (Exception ex)
        {
            outputs = []; outputSelect.ItemsSource = outputs; outputSelect.IsEnabled = setOutput.IsEnabled = false;
            outputName.Text = UiLang.T("出力一覧を取得できません", "OUTPUT LIST UNAVAILABLE"); Log("WARN", $"output scan / 0x{ex.HResult:X8}");
        }
    }
    void UpdateOutputName(string id)
    {
        var name = outputs.FirstOrDefault(x => x.Id == id)?.Name ?? (id.Length == 0 ? "NO DEFAULT OUTPUT" : "OUTPUT CHANGED / SCAN");
        outputName.Text = name; outputName.ToolTip = name + "\n" + id;
    }
    async Task SwitchOutput()
    {
        if (outputBusy || outputSelect.SelectedItem is not PlaybackOutput target) return;
        outputBusy = true; setOutput.IsEnabled = scanOutputs.IsEnabled = outputSelect.IsEnabled = false;
        SetAudioUi(state); outputName.Text = "SWITCHING / " + target.Name;
        var result = await outputSwitcher.Switch(target.Id);
        outputBusy = false; scanOutputs.IsEnabled = true;
        ScanOutputs(); SyncAudio(); Log(result.Success ? (preview ? "SIM" : "OK") : "WARN", result.Message);
        if (closeAfterSwitch) Close();
    }
    bool AudioVisible() => MainVisible() || modules.TryGetValue("meter", out var w) && w.IsVisible && w.WindowState != WindowState.Minimized;
    void SyncAudio()
    {
        var next = audio.Read();
        if (next.Available != state.Available || next.Device != state.Device) Log(next.Available ? "INFO" : "WARN", next.Available ? "default render endpoint synchronized" : next.Error);
        SetAudioUi(next);
        if (!outputBusy) UpdateOutputName(next.Device);
    }
    void SetAudioUi(AudioState next)
    {
        state = next; updatingVolume = true; volumeSlider.Value = next.Volume * 100; updatingVolume = false;
        volumeSlider.IsEnabled = mute.IsEnabled = next.Available && !outputBusy; volumeLed.Level = next.Available ? next.Volume : 0;
        foreach (var b in audioButtons) b.IsEnabled = next.Available && !outputBusy;
        audioValue.Text = next.Available ? Math.Round(next.Volume * 100).ToString("0") + "%" : "N/A";
        audioStatus.Text = !next.Available ? next.Error : next.Muted ? UiLang.T("消音中・音量は保持", "MUTED / LEVEL PRESERVED") : UiLang.T("既定の再生デバイス・有効", "DEFAULT PLAYBACK / ACTIVE");
        audioStatus.ToolTip = next.Device; mute.Content = UiLang.Caption(next.Muted ? "UNMUTE" : "MUTE"); AutomationProperties.SetName(mute, (string)mute.Content);
        peakStatus.Text = preview ? "PREVIEW / SIMULATED AUDIO" : next.Muted ? "MUTED / PEAK IS PRE-FADER" : "PEAK / PRE-FADER / NOT FFT";
    }
    void SetVolume(float value)
    {
        if (!state.Available || outputBusy) return;
        var result = audio.SetVolume(Math.Clamp(value, 0, 1)); SetAudioUi(result);
        if (result.Error.Length > 0) { Log("WARN", result.Error); volumePending = false; }
        else { volumePending = true; lastVolumeChange = DateTime.UtcNow; }
    }
    Button AudioButton(string text, string hint, Action action)
    {
        var b = CommandButton(text, hint, action); b.IsEnabled = state.Available; audioButtons.Add(b); return b;
    }
    void ToggleMute()
    {
        if (!state.Available || outputBusy) return;
        var result = audio.ToggleMute(); SetAudioUi(result);
        Log(result.Error.Length == 0 ? (preview ? "SIM" : "OK") : "WARN", result.Error.Length > 0 ? result.Error : result.Muted ? "master muted / volume preserved" : "master unmuted");
    }
    void UpdatePeaks()
    {
        if (!modules.TryGetValue("meter", out var w) || !w.IsVisible || w.WindowState == WindowState.Minimized) return;
        var peaks = audio.Peaks(); PeakSamples++;
        leftPeak.Level = peaks.Length > 0 ? peaks[0] : 0; rightPeak.Level = peaks.Length > 1 ? peaks[1] : 0;
        leftPeakLabel.Text = peaks.Length == 1 ? "M" : "L";
        if (rightPeakRow != null) rightPeakRow.Visibility = peaks.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (peaks.Length == 0) peakStatus.Text = "PEAK UNAVAILABLE / NO SYNTHETIC DATA";
        else if (!preview) peakStatus.Text = (state.Muted ? "MUTED / " : "") + (peaks.Length == 2 ? "L / R" : "MONO") + " / PRE-FADER / NOT FFT";
    }
    void Tick()
    {
        var now = DateTime.Now;
        if (MainVisible())
        {
            topTime.Text = now.ToString("yyyy.MM.dd  HH:mm:ss\n", CultureInfo.InvariantCulture) + "■ LOCAL ACTIVE";
            var p = system.Read(); SystemSamples++;
            UpdateMetric(cpuValue, cpuGraph, p.Cpu); UpdateMetric(ramValue, ramGraph, p.Ram); UpdateMetric(diskValue, diskGraph, p.Disk);
        }
        rest.Advance(); // A completed timer counts even when its module was hidden or closed.
        if (modules.TryGetValue("clock", out var cw) && cw.IsVisible)
        {
            clock?.SetTime(now); if (clockDate != null) clockDate.Text = now.ToString("yyyy.MM.dd  ddd", CultureInfo.InvariantCulture).ToUpperInvariant();
            RenderRest(cw);
        }
        if (volumePending && DateTime.UtcNow - lastVolumeChange > TimeSpan.FromMilliseconds(700))
        { volumePending = false; Log(preview ? "SIM" : "OK", $"master volume: {Math.Round(state.Volume * 100)}%"); }
    }
    static void UpdateMetric(TextBlock label, HistoryGraph graph, double? value) { label.Text = value.HasValue ? value.Value.ToString("0") + "%" : "N/A"; graph.Add(value); }
    void Log(string level, string message) { logs.Add(level, message); RefreshLog(); }
    void RefreshLog() { var offset = logView.VerticalOffset; logView.Text = string.Join(Environment.NewLine, logs.Lines); if (!logPaused) logView.ScrollToEnd(); else logView.ScrollToVerticalOffset(offset); }
    void SaveLog()
    {
        var dialog = new SaveFileDialog { FileName = "toku-control-log.txt", Filter = "Text log (*.txt)|*.txt", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllLines(dialog.FileName, logs.Lines); Log("OK", "event log saved"); } catch (Exception ex) { Log("ERROR", "log save failed / " + ex.GetType().Name); }
    }
    void Save() { var error = store.Save(settings); if (error != null) Log("WARN", error); }
    void SavePositions() { settings.Windows["main"] = WindowPlacement.Read(this); foreach (var w in modules.Values) settings.Windows[w.Key] = WindowPlacement.Read(w); Save(); }

    Button ModuleButton(string key, string label)
    {
        var b = CommandButton(label, "", () => ToggleModule(key));
        moduleButtons.Add((key, UiLang.Caption(label), b)); SyncModuleButtons(key);
        return b;
    }
    bool ModuleVisible(string key) => modules.TryGetValue(key, out var window) && window.IsVisible && window.WindowState != WindowState.Minimized;
    void SyncModuleButtons(string key)
    {
        bool on = ModuleVisible(key);
        foreach (var control in moduleButtons.Where(control => control.Key == key))
        {
            string indicator = on ? "●" : "○";
            control.Button.Content = control.Label.StartsWith("+ ", StringComparison.Ordinal)
                ? indicator + " " + control.Label[2..] : control.Label + " " + indicator;
            control.Button.ToolTip = UiLang.En ? key + (on ? " / Hide module" : " / Show module") :
                (key switch { "clock" => "時計", "meter" => "メーター", _ => "CRT設定" }) + (on ? "を隠す" : "を表示");
            AutomationProperties.SetItemStatus(control.Button, on ? "ON" : "OFF");
        }
    }
    void ToggleModule(string key)
    {
        if (!ModuleVisible(key)) { ShowModule(key); return; }
        var window = modules[key];
        settings.Windows[key] = WindowPlacement.Read(window);
        window.Hide(); Save(); Log("INFO", key + " module hidden");
    }
    void ShowModule(string key, bool reveal = true)
    {
        if (modules.TryGetValue(key, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Show();
            WindowPlacement.Place(existing, WindowPlacement.Read(existing), keepReachableTitle: true);
            if (reveal) existing.Activate();
            Log("INFO", key + " module shown"); return;
        }
        RetroWindow w;
        if (key == "clock")
        {
            w = BuildClockModule();
        }
        else if (key == "meter")
        {
            w = new("meter", "AUDIO METER", 420, 182);
            // WPF elements can have one parent; detach from a previously closed module.
            if (leftPeak.Parent is Panel lp) lp.Children.Remove(leftPeak);
            if (leftPeakLabel.Parent is Panel llp) llp.Children.Remove(leftPeakLabel);
            if (rightPeak.Parent is Panel rp) rp.Children.Remove(rightPeak);
            if (peakStatus.Parent is Panel sp) sp.Children.Remove(peakStatus);
            rightPeakRow = Retro.Row(Retro.Label("R", Retro.Cyan), rightPeak);
            var meterButtons = Retro.Row(AudioButton("MUTE", UiLang.T("マスター音量を保持してミュート切替", "Toggle mute without changing the master volume"), ToggleMute), AudioButton("-", UiLang.T("マスター音量を2ポイント下げる", "Lower master volume by 2 points"), () => SetVolume(state.Volume - .02f)), AudioButton("+", UiLang.T("マスター音量を2ポイント上げる", "Raise master volume by 2 points"), () => SetVolume(state.Volume + .02f)), Retro.Button("PIN", UiLang.T("メーターだけ最前面固定", "Toggle always on top for the meter"), () => { w.Topmost = !w.Topmost; SavePositions(); }));
            meterButtons.HorizontalAlignment = HorizontalAlignment.Center;
            var meters = Retro.Col(Retro.Row(leftPeakLabel, leftPeak), rightPeakRow, peakStatus, meterButtons);
            meters.Margin = new Thickness(14, 14, 8, 0); w.Layout.Children.Add(meters); w.Footer.Text = preview ? "PREVIEW / SIMULATED AUDIO" : "REAL ENDPOINT PEAK / 20 Hz WHEN VISIBLE";
        }
        else
        {
            w = new("crt", "CRT SETTINGS", 420, 430); var p = new StackPanel { Margin = new Thickness(10, 8, 10, 4) };
            crtControls.Clear();
            crtStateLabel = Retro.Label("", Retro.Green, 11); p.Children.Add(crtStateLabel);
            void Line(string name, Func<double> read, double max, Action<double> change, string hint)
            {
                var g = new Grid { Height = 31 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
                g.Children.Add(Retro.Label(name, Retro.Text, 11));
                var valueLabel = Retro.Label("", Retro.Cyan, 11); valueLabel.HorizontalAlignment = HorizontalAlignment.Right; valueLabel.TextWrapping = TextWrapping.NoWrap;
                var slider = new Slider { Minimum = 0, Maximum = 100, Value = read() / max * 100, SmallChange = 1, LargeChange = 10, IsMoveToPointEnabled = true, Height = 25, ToolTip = hint + UiLang.T(" / 0-100% / このアプリだけ", " / 0-100% / This app only") };
                AutomationProperties.SetName(slider, name);
                crtControls.Add(name, (slider, valueLabel, read, max));
                slider.ValueChanged += (_, _) =>
                {
                    if (syncingCrtControls) return;
                    change(slider.Value / 100 * max); ApplyAll();
                    crtSaveTimer.Stop(); crtSaveTimer.Start();
                };
                slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => CommitCrtChanges())); slider.LostKeyboardFocus += (_, _) => CommitCrtChanges();
                Grid.SetColumn(slider, 1); Grid.SetColumn(valueLabel, 2); g.Children.Add(slider); g.Children.Add(valueLabel); p.Children.Add(g);
            }
            Line("SCANLINE", () => settings.Scanline, .18, v => settings.Scanline = v, UiLang.T("横方向の走査線を濃くする", "Darken horizontal scanlines"));
            Line("BLOOM", () => settings.Bloom, .5, v => settings.Bloom = v, UiLang.T("明るい文字と線の光をにじませる", "Spread the glow of bright text and lines"));
            Line("RGB EDGE", () => settings.Rgb, .5, v => settings.Rgb = v, UiLang.T("赤と青の輪郭を左右にずらす", "Offset red and blue edges"));
            Line("NOISE", () => settings.Noise, .08, v => settings.Noise = v, UiLang.T("静止した粒状ノイズを重ねる", "Add static grain"));
            Line("VIGNETTE", () => settings.Vignette, .35, v => settings.Vignette = v, UiLang.T("画面の周辺を暗くする", "Darken the edges"));
            p.Children.Add(Retro.Row(Retro.Button("TEXT -", UiLang.T("文字を小さく（最小11）", "Smaller text (min 11)"), () => ChangeText(-1)), Retro.Button("TEXT +", UiLang.T("文字を大きく（最大14）", "Larger text (max 14)"), () => ChangeText(1)), Retro.Button("RAW", UiLang.T("CRT効果をOFF", "Turn off CRT effects"), () => { settings.Crt = false; ApplyAll(); Save(); })));
            p.Children.Add(Retro.Row(CommandButton("RESTORE", UiLang.T("CRT設定を初期値へ戻す", "Restore default CRT settings"), RestoreCrt), Retro.Button("CRT ON", UiLang.T("CRT効果をON", "Turn on CRT effects"), () => { settings.Crt = true; ApplyAll(); Save(); })));
            p.Children.Add(Retro.Box("LIVE PREVIEW", Retro.Col(
                Retro.Label("TOKU CONTROL", Retro.Green, 18),
                Retro.Label("RGB EDGE / 0123456789", Retro.Cyan, 12),
                Retro.Row(new Border { Width = 80, Height = 5, Background = Retro.Red, Margin = new Thickness(3) }, new Border { Width = 80, Height = 5, Background = Retro.Green, Margin = new Thickness(3) }, new Border { Width = 80, Height = 5, Background = Retro.Cyan, Margin = new Thickness(3) }))));
            w.Layout.Children.Add(p); w.Footer.Text = "STATIC FX / NO FLICKER / NO BEEP";
        }
        // Keep modules independent when the console is minimized, and recoverable
        // through the taskbar / Alt+Tab instead of hiding their taskbar entries.
        modules.Add(key, w); w.ShowInTaskbar = true; w.Apply(settings);
        w.SourceInitialized += (_, _) =>
        {
            if (settings.Windows.TryGetValue(key, out var saved)) WindowPlacement.Place(w, saved, keepReachableTitle: true);
            else WindowPlacement.PlaceNewModule(this, w, modules.Values);
        };
        w.IsVisibleChanged += (_, _) => SyncModuleButtons(key);
        w.StateChanged += (_, _) => SyncModuleButtons(key);
        w.OnPin = SavePositions;
        w.TitleDragFinished += () =>
        {
            if (shuttingDown || !w.IsVisible || w.WindowState != WindowState.Normal) return;
            settings.Windows["main"] = WindowPlacement.Read(this);
            settings.Windows[key] = WindowPlacement.Read(w);
            Save();
        };
        w.Closing += (_, _) => settings.Windows[key] = WindowPlacement.Read(w);
        w.Closed += (_, _) =>
        {
            modules.Remove(key);
            SyncModuleButtons(key);
            if (key == "crt") { crtControls.Clear(); crtStateLabel = null; CommitCrtChanges(); }
            if (key == "meter") audioButtons.RemoveAll(b => Window.GetWindow(b) == w);
            if (!shuttingDown) { Save(); Log("INFO", key + " module closed"); }
        };
        w.LocationChanged += (_, _) => { if (w.IsLoaded && w.WindowState == WindowState.Normal) settings.Windows[key] = WindowPlacement.Read(w); };
        w.Show(); if (key == "crt") SyncCrtControls(); if (reveal) w.Activate(); Tick(); Log("OK", key + " module opened");
    }
    void CommitCrtChanges() { crtSaveTimer.Stop(); Save(); }
    void SyncCrtControls()
    {
        syncingCrtControls = true;
        try
        {
            foreach (var control in crtControls.Values)
            {
                double percent = control.Read() / control.Maximum * 100;
                control.Slider.Value = percent; control.Slider.IsEnabled = settings.Crt;
                control.Value.Text = Math.Round(percent).ToString("0", CultureInfo.InvariantCulture) + "%";
            }
            if (crtStateLabel != null)
            {
                crtStateLabel.Text = settings.Crt ? "CRT ON / LIVE / ALL APP WINDOWS" : "RAW / FX OFF - PRESS CRT ON";
                crtStateLabel.Foreground = settings.Crt ? Retro.Green : Retro.Amber;
            }
        }
        finally { syncingCrtControls = false; }
    }
    void ChangeText(double delta)
    {
        settings.TextSize = Math.Clamp(settings.TextSize + delta, 11, 14);
        ApplyAll(); Save(); Log("OK", "text size: " + settings.TextSize);
    }
    void ApplyAll()
    {
        Apply(settings); foreach (var w in modules.Values) w.Apply(settings);
        fileDeck?.Apply(settings);
        diskDeck?.Apply(settings);
        // Keep headings and instruments at their calibrated size; scale small labels.
        void Labels(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is TextBlock t && t.FontSize >= 11 && t.FontSize <= 14) t.FontSize = settings.TextSize;
                Labels(child);
            }
        }
        Labels(Layout); foreach (var w in modules.Values) Labels(w.Layout);
        SyncCrtControls();
        if (raw != null) raw.Content = settings.Crt ? "RAW" : "CRT ON";
    }
    void RestoreCrt()
    {
        settings.Crt = true; settings.Scanline = .08; settings.Bloom = .22; settings.Noise = .025; settings.Rgb = .25; settings.Vignette = .15;
        ApplyAll(); Save(); Log("OK", "CRT profile restored");
    }
    void Arrange(bool show)
    {
        if (show) { ShowModule("clock", false); ShowModule("meter", false); ShowModule("crt", false); }
        var visible = new[] { "clock", "meter", "crt" }.Where(k => modules.ContainsKey(k) && modules[k].IsVisible).Select(k => modules[k]).ToArray();
        if (!WindowPlacement.Tile(this, visible))
        {
            Footer.Text = "NOT ENOUGH SCREEN SPACE FOR VERTICAL STACK";
            Log("WARN", "not enough work area to tile modules without overlap"); return;
        }
        foreach (var window in visible) window.Activate();
        SavePositions(); Log("OK", "modules stacked beside console / aligned rectangle");
    }

    public async Task ModuleChecks(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, object>();
        try
        {
            await Task.Delay(1000);
            Button FindButton(string name)
            {
                Button? Find(DependencyObject parent)
                {
                    if (parent is Button b && AutomationProperties.GetAutomationId(b) == name) return b;
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                    { var found = Find(VisualTreeHelper.GetChild(parent, i)); if (found != null) return found; }
                    return null;
                }
                return Find(Layout) ?? throw new InvalidOperationException("Missing button " + name);
            }
            void Click(string name) => FindButton(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            object Bounds(Window w) { var r = WindowPlacement.NativeBounds(w); return new { r.X, r.Y, r.Width, r.Height, w.ActualWidth, w.ActualHeight }; }
            bool Usable(RetroWindow w)
            {
                var r = WindowPlacement.NativeBounds(w); var dpi = VisualTreeHelper.GetDpi(w);
                return w.IsVisible && w.WindowState == WindowState.Normal && r.Width >= w.Width * dpi.DpiScaleX - 2 && r.Height >= w.Height * dpi.DpiScaleY - 2;
            }
            checks["mainBounds"] = Bounds(this);
            checks["startupClockBounds"] = Bounds(modules["clock"]);
            checks["startupMeterBounds"] = Bounds(modules["meter"]);
            Rect mainBefore = WindowPlacement.NativeBounds(this), meterBefore = WindowPlacement.NativeBounds(modules["meter"]);
            Click("+ CRT settings"); await Task.Delay(200);
            checks["crtBounds"] = Bounds(modules["crt"]);
            checks["crtButtonCreatesUsableNativeWindow"] = Usable(modules["crt"]);
            checks["crtOnScreenWithoutRetilingOthers"] = WindowPlacement.WorkArea(modules["crt"]).Contains(WindowPlacement.NativeBounds(modules["crt"])) &&
                WindowPlacement.NativeBounds(this) == mainBefore && WindowPlacement.NativeBounds(modules["meter"]) == meterBefore;
            checks["crtActivated"] = modules["crt"].IsActive;
            var firstMeter = modules["meter"];
            Click("SPAWN METER");
            checks["visibleMeterButtonHides"] = !firstMeter.IsVisible && AutomationProperties.GetItemStatus(FindButton("METER")) == "OFF";
            Click("METER"); await Task.Delay(200);
            checks["meterBounds"] = Bounds(modules["meter"]);
            checks["spawnMeterShowsUsableNativeWindow"] = Usable(modules["meter"]);
            checks["meterReusesPositionAndAllButtonStates"] = ReferenceEquals(firstMeter, modules["meter"]) &&
                WindowPlacement.NativeBounds(firstMeter) == meterBefore && AutomationProperties.GetItemStatus(FindButton("SPAWN METER")) == "ON";
            checks["meterActivated"] = modules["meter"].IsActive;
            checks["modulesDiscoverableInTaskbar"] = modules.Values.All(w => w.ShowInTaskbar);
            Click("+ clock module"); checks["clockNavHides"] = !modules["clock"].IsVisible;
            Click("SHOW CLOCK"); checks["clockPanelRestores"] = Usable(modules["clock"]);
            Click("+ modules"); checks["modulesPanelOpens"] = section == "modules";
            Click("+ modules"); checks["modulesPanelReturns"] = section == "local";
            Click("HIDE ALL"); Click("SPAWN METER"); await Task.Delay(100);
            checks["hiddenMeterRevealed"] = Usable(modules["meter"]) && WindowPlacement.NativeBounds(firstMeter) == meterBefore;
            modules["meter"].WindowState = WindowState.Minimized;
            Click("SPAWN METER"); await Task.Delay(100);
            checks["minimizedMeterRestored"] = Usable(modules["meter"]);
            modules["crt"].Close(); Click("+ CRT settings"); await Task.Delay(100);
            checks["closedCrtRecreatedByButton"] = Usable(modules["crt"]) && WindowPlacement.WorkArea(modules["crt"]).Contains(WindowPlacement.NativeBounds(modules["crt"]));
            Click("CRT SET"); checks["secondCrtButtonHides"] = !modules["crt"].IsVisible;
            Click("HIDE ALL"); Click("CRT SET"); await Task.Delay(100);
            checks["localToolsCrtButtonReveals"] = Usable(modules["crt"]);
            Click("SPAWN METER");
            var moved = modules["meter"]; var mainRect = WindowPlacement.NativeBounds(this);
            WindowPlacement.Place(moved, new(mainRect.Right + 80, mainRect.Top + 55, true));
            var custom = WindowPlacement.NativeBounds(moved);
            Click("SPAWN METER"); Click("SPAWN METER"); await Task.Delay(100);
            checks["customMeterPositionAndPinRestored"] = Usable(moved) && WindowPlacement.NativeBounds(moved) == custom && moved.Topmost;
            // Park the meter across a work-area edge. Its title is reachable on this desktop
            // regardless of whether another physical display continues past that edge.
            void MoveMeter(Point to) => DragCheckPosition(new System.Windows.Interop.WindowInteropHelper(moved).Handle, IntPtr.Zero, (int)to.X, (int)to.Y, 0, 0, 0x0015);
            var work = WindowPlacement.WorkArea(this);
            MoveMeter(new Point(work.Right - custom.Width / 2, work.Top + 36));
            var crossingEdge = WindowPlacement.NativeBounds(moved);
            Click("METER"); Click("METER");
            checks["togglingDoesNotClampReachableMonitorEdge"] = WindowPlacement.NativeBounds(moved) == crossingEdge;
            moved.Close(); Click("METER"); moved = modules["meter"];
            checks["recreatedMeterRestoresReachableMonitorEdge"] = WindowPlacement.NativeBounds(moved) == crossingEdge && moved.Topmost;
            MoveMeter(new Point(-90000, -90000)); Click("METER"); Click("METER");
            checks["togglingRecoversUnreachableTitle"] = WindowPlacement.WorkArea(moved).Contains(WindowPlacement.NativeBounds(moved));
            MoveMeter(custom.TopLeft);
            moved.Topmost = false;
            WindowState = WindowState.Minimized; await Task.Delay(100);
            checks["modulesIndependentOfMainMinimize"] = Usable(modules["meter"]) && Usable(modules["crt"]);
            WindowState = WindowState.Normal;
            foreach (var key in new[] { "crt", "meter" }) Capture(modules[key], Path.Combine(directory, key + ".png"));
            ShowModule("clock", false);
            CheckGroupDrag(checks);
            // Negative monitor coordinates, 150% DPI, and the inclusive arranged gutter.
            var anchor = new Rect(-900, -100, 600, 400);
            checks["fourEdgesAndOverlappingWindowAttach"] = new[] { new Rect(-282, 0, 100, 80), new Rect(-1018, 0, 100, 80),
                new Rect(-800, -198, 100, 80), new Rect(-800, 318, 100, 80), new Rect(-750, 40, 100, 80) }.All(r => ModuleLayout.Attached(anchor, r, 18));
            checks["outsideGutterAndCornerDoNotAttach"] = !ModuleLayout.Attached(anchor, new(-281, 0, 100, 80), 18) &&
                !ModuleLayout.Attached(anchor, new(-282, 318, 100, 80), 18);
            checks["passed"] = checks.Where(x => x.Value is bool).All(x => x.Value is true);
            File.WriteAllText(Path.Combine(directory, "module-checks.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            Application.Current.Shutdown(checks["passed"] is true ? 0 : 1);
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString()); Application.Current.Shutdown(1); }
    }

    // Developer verification captures WPF's actual rendered UI. No volume write,
    // drive command, or launcher call is made by this path in native mode.
    public async Task CaptureChecks(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            await Task.Delay(2300);
            ShowModule("crt"); ApplyAll(); await Task.Delay(200);
            Capture(this, Path.Combine(directory, "main-crt-on.png"));
            foreach (var w in modules.Values) Capture(w, Path.Combine(directory, w.Key + ".png"));
            settings.Crt = false; ApplyAll(); await Task.Delay(150); Capture(this, Path.Combine(directory, "main-crt-off.png"));
            settings.Crt = true; ApplyAll();
            var test = new Dictionary<string, object> { ["mode"] = preview ? "preview" : "native-read-only", ["audioAvailable"] = state.Available, ["volume"] = state.Volume, ["mute"] = state.Muted, ["opticalCount"] = driveSelect.Items.Count };
            await CheckSystemPanel(directory, test);
            var firstClock = modules["clock"]; ShowModule("clock"); test["clockSingleton"] = ReferenceEquals(firstClock, modules["clock"]);
            var home = WindowPlacement.Read(this);
            WindowPlacement.Place(firstClock, new(home.X + 60, home.Y + 70, false));
            var beforeClose = WindowPlacement.Read(firstClock);
            firstClock.Close(); ShowModule("clock", false); test["clockReopen"] = modules.ContainsKey("clock");
            var afterOpen = WindowPlacement.Read(modules["clock"]);
            test["clockPositionRestored"] = Math.Abs(beforeClose.X - afterOpen.X) < 2 && Math.Abs(beforeClose.Y - afterOpen.Y) < 2;
            modules["meter"].Close(); ShowModule("meter"); test["meterReopen"] = modules.ContainsKey("meter");
            SelectSection("audio"); test["navigationFilters"] = panels["audio"].IsVisible && panels["devices"].Visibility == Visibility.Collapsed; SelectSection("local");
            bool LauncherFits()
            {
                UpdateLayout();
                var panel = panels["launcher"];
                var content = new Rect(1, 25, panel.ActualWidth - 2, panel.ActualHeight - 26);
                var buttons = Descendants<Button>(panel).ToArray();
                var bounds = buttons.Select(b => new Rect(b.TranslatePoint(new Point(), panel), b.RenderSize)).ToArray();
                return buttons.Length == LauncherChecks.Targets.Length + 2 && buttons.All(b => b.IsVisible && b.ActualHeight >= 26)
                    && bounds.All(content.Contains)
                    && bounds.SelectMany((a, i) => bounds.Skip(i + 1).Select(b => !a.IntersectsWith(b))).All(v => v);
            }
            test["launcherHomeButtonsFit"] = LauncherFits();
            test["launcherActions"] = CheckLauncherActions();
            SelectSection("launcher"); test["launcherExpandedButtonsFit"] = LauncherFits();
            Capture(this, Path.Combine(directory, "launcher.png")); SelectSection("local");
            var meter = modules["meter"]; meter.Hide(); var before = PeakSamples; await Task.Delay(300); test["hiddenMeterStopsSampling"] = before == PeakSamples; meter.Show();
            WindowState = WindowState.Minimized; var systemBefore = SystemSamples; await Task.Delay(1100); test["minimizedStopsSystemSampling"] = systemBefore == SystemSamples; WindowState = WindowState.Normal;
            test["outputListRead"] = outputSelect.Items.Count == outputs.Length;
            test["outputButtonFitsPanel"] = setOutput.TranslatePoint(new Point(0, setOutput.ActualHeight), panels["audio"]).Y <= panels["audio"].ActualHeight - 7;
            if (preview)
            {
                SetVolume(.63f); ToggleMute(); test["previewVolumeMute"] = state.Volume == .63f && state.Muted;
                var original = state;
                outputSelect.SelectedItem = outputs.Single(x => x.Id == "preview-b");
                test["selectionDoesNotSwitch"] = routes.Default(1) == "preview-a";
                await SwitchOutput(); test["previewOutputSwitch"] = state.Device == "preview-b" && state.Volume == .22f && state.Muted;
                outputSelect.SelectedItem = outputs.Single(x => x.Id == "preview-a"); await SwitchOutput();
                test["previewOutputRestoresSavedLevel"] = state == original;
                Capture(this, Path.Combine(directory, "preview-audio-operation.png"));
            }
            bool launcherScaledFits = true;
            foreach (double scale in new[] { 1.25, 1.5 })
            {
                // This is a rendering scale check, not a claim that Windows DPI changed.
                Surface.LayoutTransform = new ScaleTransform(scale, scale); Width = 1080 * scale; Height = 740 * scale; UpdateLayout(); await Task.Delay(100);
                launcherScaledFits &= LauncherFits();
                Capture(this, Path.Combine(directory, "layout-scale-" + scale.ToString(CultureInfo.InvariantCulture) + ".png"));
            }
            test["launcherScaledButtonsFit"] = launcherScaledFits;
            Surface.LayoutTransform = Transform.Identity; Width = 800; Height = 560; UpdateLayout(); await Task.Delay(100);
            Capture(this, Path.Combine(directory, "small-window.png")); test["launcherSmallButtonsFit"] = LauncherFits();
            if (preview) test["consoleScrollbars"] = await CheckConsoleScrollbars(test);
            Width = 1080; Height = 740;
            var proc = Process.GetCurrentProcess(); var start = proc.TotalProcessorTime; var watch = Stopwatch.StartNew();
            await Task.Delay(2500); proc.Refresh(); test["meterVisibleCpuPercentOfMachine"] = (proc.TotalProcessorTime - start).TotalMilliseconds / watch.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100; test["workingSetMiB"] = proc.WorkingSet64 / 1048576.0;
            modules["meter"].Hide(); start = proc.TotalProcessorTime; watch.Restart(); await Task.Delay(2500); proc.Refresh(); test["meterHiddenCpuPercentOfMachine"] = (proc.TotalProcessorTime - start).TotalMilliseconds / watch.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
            test["peakSamples"] = PeakSamples; test["systemSamples"] = SystemSamples;
            var required = new[] { "clockSingleton", "clockReopen", "clockPositionRestored", "meterReopen", "navigationFilters", "hiddenMeterStopsSampling", "minimizedStopsSystemSampling", "launcherHomeButtonsFit", "launcherExpandedButtonsFit", "launcherScaledButtonsFit", "launcherSmallButtonsFit", "launcherActions" };
            bool passed = required.All(key => test[key] is true) && test["systemPanelPassed"] is true && test["outputListRead"] is true && test["outputButtonFitsPanel"] is true && (!preview || new[] { "consoleScrollbars", "previewVolumeMute", "selectionDoesNotSwitch", "previewOutputSwitch", "previewOutputRestoresSavedLevel" }.All(key => test[key] is true));
            test["passed"] = passed;
            File.WriteAllText(Path.Combine(directory, "ui-checks.json"), JsonSerializer.Serialize(test, new JsonSerializerOptions { WriteIndented = true }));
            Application.Current.Shutdown(passed ? 0 : 1);
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(directory, "capture-error.txt"), ex.ToString()); Application.Current.Shutdown(1); }
    }
    internal static void Capture(Window window, string path)
    {
        window.UpdateLayout(); var visual = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(window); var image = new RenderTargetBitmap(Math.Max(1, (int)(visual.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)(visual.ActualHeight * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(visual); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var file = File.Create(path); encoder.Save(file);
    }
}

static class Checks
{
    public static int Run(string[] args)
    {
        var i = Array.IndexOf(args, "--result"); var path = i >= 0 && i + 1 < args.Length ? args[i + 1] : Path.Combine(Path.GetTempPath(), "toku-control-checks.json");
        var results = new Dictionary<string, object>(); bool passed = true;
        void Check(string name, bool ok) { results[name] = ok; passed &= ok; }
        string temp = Path.Combine(Path.GetTempPath(), "toku-control-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try
        {
            var store = new SettingsStore(temp); File.WriteAllText(store.FilePath, "{broken-json"); var value = store.Load();
            Check("corruptSettingsDefaults", value.Crt && store.Warning != null); Check("corruptSettingsPreserved", Directory.GetFiles(temp, "*.invalid-*").Length == 1);
            value.Scanline = 100; value.Windows["clock"] = new(-9999, -8888, true, 420, 212); Check("atomicSettingsSave", store.Save(value) == null);
            var reload = store.Load(); Check("settingsClamp", reload.Scanline == .18); Check("windowPositionRoundTrip", reload.Windows["clock"].Pin && reload.Windows["clock"].X == -9999);
            Check("windowSizeRoundTrip", reload.Windows["clock"].Width == 420 && reload.Windows["clock"].Height == 212);
            File.WriteAllText(store.FilePath, "{\"Windows\":{\"main\":{\"X\":20,\"Y\":30,\"Pin\":false}}}");
            var legacy = new SettingsStore(temp).Load(); Check("legacyWindowSettingsCompatible", legacy.Windows["main"].X == 20 && legacy.Windows["main"].Width == null && legacy.Windows["main"].Height == null);
            Check("legacyLanguage", legacy.Language == "ja");
            legacy.Language = "invalid"; legacy.Normalize();
            Check("unknownLanguageFallsBack", legacy.Language == "ja");
            Check("languagePreservesSettings", ConsoleWindow.SaveLanguage(store, legacy, "en", out _) &&
                store.Load() is { Language: "en" } saved && saved.Windows["main"].X == 20);
            Check("languageFailedSaveRollsBack", !ConsoleWindow.SaveLanguage(new SettingsStore(store.FilePath), legacy, "ja", out var failure)
                && failure != null && legacy.Language == "en" && store.Load().Language == "en");
            Check("languageRestartKeepsProfile", UiLang.RestartInfo("TokuControl.exe", "user data", true).ArgumentList
                .SequenceEqual(new[] { "--data-dir", "user data", "--preview" }));
            legacy.Windows["main"] = new(20, 30, false, double.NaN, -10); store.Save(legacy);
            Check("invalidWindowSizesIgnored", store.Load().Windows["main"].Width == null && store.Load().Windows["main"].Height == null);
            var ring = new RingLog(); for (int n = 0; n < 1500; n++) ring.Add("TEST", n.ToString()); Check("logBound1000", ring.Lines.Count == 1000); Check("logPreservesNewest", ring.Lines.Last().EndsWith("1499"));
            ring.Clear(); Check("logClear", ring.Lines.Count == 0);
            using var simulated = new PreviewAudio(); simulated.SetVolume(.37f); simulated.ToggleMute(); Check("mutePreservesLevel", simulated.Read().Volume == .37f && simulated.Read().Muted); Check("volumeClamp", simulated.SetVolume(5).Volume == 1);
            using var native = new CoreAudio(); var a = native.Read(); results["nativeRead"] = a; Check("nativeReadNoThrow", true);
            foreach (var test in RoutingChecks.Run().GetAwaiter().GetResult()) Check(test.Key, test.Value);
            foreach (var test in LauncherChecks.Run()) Check(test.Key, test.Value);
            foreach (var test in UpdaterChecks.Run().GetAwaiter().GetResult()) Check(test.Key, test.Value);
            foreach (var test in SecurityRadarChecks.Run().GetAwaiter().GetResult()) Check(test.Key, test.Value);
            using var routes = new WindowsOutputRoutes(); results["nativeOutputs"] = routes.List();
            results["nativeDefaults"] = Enumerable.Range(0, 3).Select(routes.Default).ToArray();
            var probe = new SystemProbe(); probe.Read(); Thread.Sleep(1200); var p = probe.Read(); results["systemRead"] = p; Check("systemValuesValid", p.Cpu is >= 0 and <= 100 && p.Ram is >= 0 and <= 100 && p.Disk is >= 0 and <= 100);
            Check("displayInteropSizes", SystemInformation.InteropSizesValid);
            Check("fractionalRefreshAndUnavailableFormatting", SystemInformation.RefreshRate(60000d / 1001) == "59.94 Hz" && SystemInformation.RefreshRate(null) == "N/A" && SystemInformation.Capacity(null) == "N/A");
            var machine = SystemInformation.Read(); results["machineSnapshot"] = machine;
            Check("machineRead", machine.LogicalProcessors > 0 && machine.UsableBytes > 0 && machine.Cpu != "UNAVAILABLE" && machine.Windows.Length > 0);
            Check("activeDisplayRead", machine.Monitors.Length > 0 && machine.Monitors.Any(m => m.Primary) && machine.Monitors.All(m => m.Width > 0 && m.Height > 0));
            results["opticalDevices"] = OpticalDrives.Scan();
            results["osWritesPerformed"] = false;
        }
        catch (Exception ex) { passed = false; results["exception"] = ex.ToString(); }
        results["passed"] = passed; Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!); File.WriteAllText(path, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true })); return passed ? 0 : 1;
    }
}
