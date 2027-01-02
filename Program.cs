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
        var moduleCheck = Option("--module-check-dir");
        if (moduleCheck != null && (!preview || string.IsNullOrWhiteSpace(Option("--data-dir")))) return 2;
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
            if (args.Contains("--disk-deck-demo") && args.Contains("--districts") && diskCheck == null)
                disk.ShowDistrictSample();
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
        if (moduleCheck != null) main.Loaded += async (_, _) => await main.ModuleChecks(moduleCheck);
        if (crtCheck != null) main.Loaded += async (_, _) => await main.CrtChecks(crtCheck);
        if (layoutCheck != null) main.Loaded += async (_, _) => await main.LayoutChecks(layoutCheck);
        if (gallery != null) main.Loaded += async (_, _) => await main.CaptureGallery(gallery);
        if (updateCheck != null) main.Loaded += async (_, _) => await main.CaptureUpdateChecks(updateCheck);
        if (radarCheck != null) main.Loaded += async (_, _) => await main.CaptureRadarChecks(radarCheck);
        if (intelCheck != null) main.Loaded += async (_, _) => await main.CaptureIntelChecks(intelCheck, args.Contains("--intel-live-check-dir"));
        else if (args.Contains("--open-intel")) main.Loaded += (_, _) => main.OpenIntel();
        else if (args.Contains("--open-globe")) main.Loaded += (_, _) => main.OpenGlobe();
        else if (args.Contains("--open-sensors")) main.Loaded += (_, _) => main.OpenSensors();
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
                MessageBox.Show(UiLang.T("言語を保存しました。GCM-90 を手動で開き直してください。",
                    "Language saved. Please reopen GCM-90 manually."), "GCM-90", MessageBoxButton.OK, MessageBoxImage.Warning);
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
    readonly Dictionary<string, HomeCard> panels = new();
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
    readonly LedMeter leftPeak = new() { Height = 10, VerticalAlignment = VerticalAlignment.Center }, rightPeak = new() { Height = 10, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock peakStatus = Retro.Label("PEAK / PRE-FADER", Retro.Dim, 10);
    readonly TextBlock leftPeakLabel = Retro.Label("L", Retro.Cyan);
    DockPanel? rightPeakRow;
    Border crtPreview = null!;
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

    public ConsoleWindow(SettingsStore store, Settings profile, bool preview, bool enableUpdates = true, TimeProvider? timerTime = null) : base("main", "GCM-90 v" + GithubUpdates.AppVersion + " -- LOCAL SYSTEM CONSOLE --", 1320, 860, true)
    {
        this.store = store; this.preview = preview; settings = profile;
        Retro.UseConsoleScrollBars(this);
        rest = new HackerRest(new HackerJournal(Path.Combine(store.DirectoryPath, preview ? "nemumaru-preview" : "nemumaru")), timerTime ?? TimeProvider.System);
        rest.Load();
        InitializeUpdates(enableUpdates);
        routes = preview ? new PreviewOutputRoutes() : new WindowsOutputRoutes();
        outputSwitcher = new(routes);
        audio = preview ? new PreviewAudio((PreviewOutputRoutes)routes) : new CoreAudio();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var console = Layout;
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
        var help = Retro.Row(BuildHomeActions(), LanguageButton(), QuickGuideWindow.Entry(this, QuickGuideWindow.Topic.Home),
            Retro.Button(UiLang.T("このアプリについて", "About"), UiLang.T("開発元と公式サイトを表示", "Developer and official site"), () => AboutWindow.Open(this, preview)));
        Grid.SetColumn(help, 1); headerGrid.Children.Add(help);
        Grid.SetColumn(topTime, 2); headerGrid.Children.Add(topTime);
        DockPanel.SetDock(headerGrid, Dock.Top); console.Children.Add(headerGrid);
        if (preview)
        {
            var notice = Retro.Label(UiLang.T("プレビュー  /  音量とモニターは模擬データ", "PREVIEW / SIMULATED AUDIO & MONITORS"), Retro.Amber, 12);
            DockPanel.SetDock(notice, Dock.Top); console.Children.Add(notice);
        }
        DockPanel.SetDock(homeOptions, Dock.Top); console.Children.Add(homeOptions);
        var logPanel = BuildLog(); DockPanel.SetDock(logPanel, Dock.Bottom); console.Children.Add(logPanel);
        var middle = new Grid { Margin = new Thickness(5, 0, 5, 2) };
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(157) }); middle.ColumnDefinitions.Add(new ColumnDefinition());
        middle.Children.Add(BuildNavigation());
        AddPanel("devices", UiLang.T("ドライブ操作  /  DRIVE", "DRIVE CONTROL"), BuildDrive(), 234);
        AddPanel("audio", UiLang.T("音量・出力  /  AUDIO", "AUDIO CONTROL"), BuildAudio(), 234);
        panels.Add("clock", BuildClockModule());
        AddPanel("system", UiLang.T("システム情報  /  SYSTEM PULSE", "SYSTEM PULSE"), BuildSystem(), 195);
        AddPanel("launcher", UiLang.T("ランチャー  /  QUICK LAUNCH", "QUICK LAUNCH"), BuildLaunch(), 195);
        AddPanel("crt", UiLang.T("表示・CRT設定  /  CRT", "CRT SETTINGS"), BuildCrtPanel(), 218);
        monitorDeck = new(settings, preview, Save, store.DirectoryPath);
        AddPanel("monitors", preview ? "MONITOR DECK / DEMO / ON・OFF" : "MONITOR DECK / ON・OFF", monitorDeck, 0);
        foreach (var pair in monitorDeck.Cards) panels.Add(pair.Key, pair.Value);
        boardScroll = BuildWorkspace();
        Grid.SetColumn(boardScroll, 1);
        middle.Children.Add(boardScroll);
        console.Children.Add(middle);
        headerGrid.SizeChanged += (_, _) =>
        {
            bool compact = headerGrid.ActualWidth < 830;
            headerGrid.ColumnDefinitions[2].Width = new GridLength(compact ? 0 : 188);
            topTime.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        };
        Footer.Text = UiLang.T("準備完了   ローカル動作                     CRT オン / 効果音 オフ", "READY.     LOCAL ONLY                        CRT: ON / SOUND: OFF");
        AddHandler(Mouse.MouseEnterEvent, new MouseEventHandler((_, e) => Hint(e.OriginalSource as DependencyObject)), true);
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => Hint(e.NewFocus as DependencyObject)), true);
        ApplyAll();
        Loaded += (_, _) =>
        {
            // Preserve the saved display and ignore obsolete standalone module coordinates.
            if (!settings.Windows.TryGetValue("home", out var pos) && settings.Windows.TryGetValue("main", out var old))
                pos = old with { Width = Math.Max(Width, old.Width ?? 0), Height = Math.Max(Height, old.Height ?? 0) };
            WindowPlacement.Place(this, pos);
            settings.Windows["home"] = WindowPlacement.Read(this);
            LayoutHome();
            Log("LOCAL", preview ? "preview console ready; OS writes disabled" : "console ready / local services only");
            if (store.Warning != null) Log("WARN", store.Warning);
            ScanOutputs(); SyncAudio(); ScanDrives(); Tick(); slowTimer.Start(); audioTimer.Start(); peakTimer.Start();
            _ = RefreshSystemInfoAsync();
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
                { SelectSection("clock"); Tick(); return; }
                Relaunch = languageRestartRequested;
                monitorClosing = true; IsEnabled = false;
                await monitorDeck.DisposeAsync();
                monitorCloseReady = true; monitorClosing = false;
                _ = Dispatcher.BeginInvoke(Close); return;
            }
            shuttingDown = true;
            CancelHomeDrag();
            slowTimer.Stop(); audioTimer.Stop(); peakTimer.Stop(); crtSaveTimer.Stop();
            settings.Windows["home"] = WindowPlacement.Read(this);
            clockRadar?.Bind(null);
            radarWindow?.Close();
            intelWindow?.Close();
            diskDeck?.Close();
            fileDeck?.Close();
            audio.Dispose(); routes.Dispose(); var error = store.Save(settings);
            if (error != null) MessageBox.Show(error + "\n" + store.FilePath, "GCM-90", MessageBoxButton.OK, MessageBoxImage.Warning);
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
    void AddPanel(string key, string name, UIElement content, double minimum) =>
        panels.Add(key, new HomeCard(key, name, content) { MinHeight = minimum });
    static Button CommandButton(string command, string hint, Action action)
    {
        var button = Retro.Button(UiLang.Caption(command), hint, action);
        AutomationProperties.SetAutomationId(button, command);
        return button;
    }

    Border BuildNavigation()
    {
        var p = new StackPanel { Margin = new Thickness(4) };
        foreach (var (key, name) in new[] { ("local", "local options"), ("devices", "devices"), ("audio", "audio"), ("clock", "clock module"), ("system", "system pulse"), ("monitors", "monitor deck"), ("files", "file deck"), ("disk", "disk deck"), ("security", "security radar"), ("intel", "intel stream"), ("launcher", "launcher"), ("crt", "CRT settings"), ("updates", "updates") })
        {
            var b = CommandButton("+ " + name, UiLang.En ? "Open " + name : UiLang.Caption("+ " + name)[2..] + "を表示", () => SelectSection(key));
            b.FontSize = 11; b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 1, 0, 1); b.BorderThickness = new Thickness(0); b.Height = 26;
            nav.Add(key, b); p.Children.Add(b);
        }
        p.Children.Add(Retro.Label("──────────────", Retro.Dim, 10));
        p.Children.Add(Retro.Label(UiLang.T("[ ローカル ]\n利用状況の送信なし\n\n更新は任意", "[ LOCAL BUS ]\nNO TELEMETRY\n\nUPDATES / OPTIONAL"), Retro.Dim, 9));
        nav["local"].Background = Retro.Title;
        return new Border { BorderBrush = Retro.Border, BorderThickness = new Thickness(1), Margin = new Thickness(4), Child = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
    }
    internal void OpenSensors()
    {
        settings.Monitors.Enabled = settings.Monitors.Sensors = true;
        monitorDeck.ApplyOptions();
        SelectSection("monitors");
        Dispatcher.InvokeAsync(() =>
        {
            if (!shuttingDown && !monitorClosing && IsVisible) monitorDeck.FocusSensors();
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }
    void SelectSection(string key)
    {
        if (key == "monitors") { SelectSection("local"); RevealCard("monitors"); return; }
        if (key == "files") { OpenFileDeck(); return; }
        if (key == "disk") { OpenDiskDeck(); return; }
        if (key == "security") { ShowSecurityRadar(); return; }
        if (key == "intel") { ShowIntelStream(); return; }
        if (key == "updates") { ShowUpdates(); return; }
        if (key == section && key != "local") key = "local";
        CancelHomeDrag();
        section = key;
        if (key != "local") editingHome = false;
        foreach (var entry in nav) entry.Value.Background = entry.Key == key ? Retro.Title : Retro.Background;
        SetSystemExpanded(key == "system");
        LayoutHome();
        boardScroll.ScrollToHome();
        if (key is "clock" or "local") RenderClock(DateTime.Now);
        if (key == "audio" && !outputBusy) SyncAudio();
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
        DockPanel Channel(TextBlock label, LedMeter meter)
        {
            var channel = new DockPanel { Height = 15, Margin = new Thickness(0, 0, 4, 1) };
            label.Margin = new Thickness(2, 0, 3, 0);
            label.FontSize = 10;
            DockPanel.SetDock(label, Dock.Left);
            channel.Children.Add(label);
            channel.Children.Add(meter);
            return channel;
        }
        rightPeakRow = Channel(Retro.Label("R", Retro.Cyan), rightPeak);
        var level = new DockPanel();
        var controls = Retro.Row(AudioButton("UP", UiLang.T("音量を2ポイント上げる", "Raise volume by 2 points"), () => SetVolume(state.Volume + .02f)),
            AudioButton("DOWN", UiLang.T("音量を2ポイント下げる", "Lower volume by 2 points"), () => SetVolume(state.Volume - .02f)), mute);
        foreach (Button b in controls.Children)
        {
            b.Margin = new Thickness(2);
            b.Padding = new Thickness(4, 2, 4, 2);
            b.FontSize = 11;
        }
        DockPanel.SetDock(controls, Dock.Right);
        level.Children.Add(controls);
        level.Children.Add(audioValue);
        peakStatus.ToolTip = UiLang.T("再生出力のピーク値。音量調整前の信号で、消音中にも反応する場合があります。", "Playback peak before master volume. May respond even while muted.");
        peakStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        peakStatus.TextWrapping = TextWrapping.NoWrap;
        peakStatus.Margin = new Thickness(2);
        var meters = Retro.Col(level, Channel(leftPeakLabel, leftPeak), rightPeakRow, peakStatus);
        meters.VerticalAlignment = VerticalAlignment.Center;
        var mixer = new DockPanel { MinHeight = 100 };
        DockPanel.SetDock(fader, Dock.Left);
        mixer.Children.Add(fader);
        mixer.Children.Add(meters);
        outputName.TextTrimming = TextTrimming.CharacterEllipsis; outputName.TextWrapping = TextWrapping.NoWrap;
        outputSelect.ToolTip = UiLang.T("出力を選び「出力を切替」で確定。選ぶだけでは切り替えません", "Choose an output, then click SET OUTPUT to switch");
        AutomationProperties.SetName(outputSelect, UiLang.T("再生デバイス", "Playback output"));
        setOutput = CommandButton("SET OUTPUT", UiLang.T("通常再生の既定出力（Console / Multimedia）を切り替えます。通話用と音量は保持", "Change default playback for Console and Multimedia. Keep call output and volume"), () => _ = SwitchOutput());
        scanOutputs = CommandButton("SCAN", UiLang.T("使用可能な再生出力を再検出", "Rescan playback devices"), ScanOutputs);
        return Retro.Col(mixer, audioStatus, outputName, outputSelect, Retro.Row(setOutput, scanOutputs));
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
    bool AudioVisible() => MainVisible() && InHomeViewport(panels["audio"]);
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
        if (!next.Available) peakStatus.Text = "PEAK UNAVAILABLE";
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
        if (!MainVisible() || !InHomeViewport(leftPeak)) return;
        var peaks = audio.Peaks(); PeakSamples++;
        leftPeak.Level = peaks.Length > 0 ? peaks[0] : 0; rightPeak.Level = peaks.Length > 1 ? peaks[1] : 0;
        leftPeakLabel.Text = peaks.Length == 1 ? "M" : "L";
        if (rightPeakRow != null) rightPeakRow.Visibility = peaks.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (peaks.Length == 0) peakStatus.Text = UiLang.T("ピーク値を取得できません", "PEAK UNAVAILABLE");
        else peakStatus.Text = (state.Muted ? "MUTED  /  " : "") + (peaks.Length > 1 ? "L / R" : "MONO") + (preview ? "  ·  DEMO" : "  ·  PRE-FADER");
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
        RenderClock(now);
        if (volumePending && DateTime.UtcNow - lastVolumeChange > TimeSpan.FromMilliseconds(700))
        { volumePending = false; Log(preview ? "SIM" : "OK", $"master volume: {Math.Round(state.Volume * 100)}%"); }
    }
    void RenderClock(DateTime now)
    {
        if (MainVisible() && panels.TryGetValue("clock", out var cw) && cw.IsVisible)
        {
            clock?.SetTime(now); if (clockDate != null) clockDate.Text = now.ToString("yyyy.MM.dd  ddd", CultureInfo.InvariantCulture).ToUpperInvariant();
            RenderRest(cw);
        }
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
    UIElement BuildCrtPanel()
    {
        var p = new StackPanel();
        crtStateLabel = Retro.Label("", Retro.Green, 10);
        p.Children.Add(crtStateLabel);
        void Line(string name, Func<double> read, double max, Action<double> change, string hint)
        {
            var g = new Grid { Height = 25 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.Children.Add(Retro.Label(name, Retro.Text, 11));
            var valueLabel = Retro.Label("", Retro.Cyan, 11); valueLabel.HorizontalAlignment = HorizontalAlignment.Right; valueLabel.TextWrapping = TextWrapping.NoWrap;
            var slider = new Slider { Minimum = 0, Maximum = 100, Value = read() / max * 100, SmallChange = 1, LargeChange = 10, IsMoveToPointEnabled = true, Height = 23, Margin = new Thickness(3, 1, 3, 1), ToolTip = hint + UiLang.T(" / 0-100% / このアプリだけ", " / 0-100% / This app only") };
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
        raw = Retro.Button("RAW", UiLang.T("CRT効果を切り替える", "Toggle CRT effects"), () =>
        {
            settings.Crt = !settings.Crt;
            ApplyAll();
            Save();
            Log("OK", settings.Crt ? "CRT enabled" : "RAW display / CRT disabled");
        });
        var actions = new UniformGrid { Columns = 5, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 490 };
        actions.Children.Add(Retro.Button("TEXT -", UiLang.T("文字を小さく（最小11）", "Smaller text (min 11)"), () => ChangeText(-1)));
        actions.Children.Add(Retro.Button("TEXT +", UiLang.T("文字を大きく（最大14）", "Larger text (max 14)"), () => ChangeText(1)));
        actions.Children.Add(CommandButton("DIM", UiLang.T("発光を弱める", "Dim glow"), () => { settings.Bloom = .06; ApplyAll(); Save(); Log("OK", "phosphor dimmed"); }));
        actions.Children.Add(raw);
        actions.Children.Add(CommandButton("RESTORE", UiLang.T("CRT設定を初期値へ戻す", "Restore default CRT settings"), RestoreCrt));
        foreach (Button b in actions.Children) { b.Padding = new Thickness(2); b.Margin = new Thickness(2); b.FontSize = 11; }
        p.Children.Add(actions);
        crtPreview = Retro.Box("LIVE PREVIEW", Retro.Col(Retro.Label("GCM-90", Retro.Green, 18),
            Retro.Label("RGB EDGE / 0123456789", Retro.Cyan, 12),
            Retro.Row(new Border { Width = 80, Height = 5, Background = Retro.Red, Margin = new Thickness(3) },
                new Border { Width = 80, Height = 5, Background = Retro.Green, Margin = new Thickness(3) },
                new Border { Width = 80, Height = 5, Background = Retro.Cyan, Margin = new Thickness(3) })));
        crtPreview.Visibility = Visibility.Collapsed;
        p.Children.Add(crtPreview);
        return p;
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
        Apply(settings);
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
        Labels(Layout);
        SyncCrtControls();
        if (raw != null)
        {
            string caption = settings.Crt ? "RAW" : "CRT ON";
            raw.Content = caption;
            AutomationProperties.SetName(raw, caption);
        }
    }
    void RestoreCrt()
    {
        settings.Crt = true; settings.Scanline = .08; settings.Bloom = .22; settings.Noise = .025; settings.Rgb = .25; settings.Vignette = .15;
        ApplyAll(); Save(); Log("OK", "CRT profile restored");
    }
    // Developer verification captures WPF's actual rendered UI. No volume write,
    // drive command, or launcher call is made by this path in native mode.
    public async Task CaptureChecks(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            await Task.Delay(2300);
            SetHomeVisible("crt", true); ApplyAll(); await Task.Delay(200);
            Capture(this, Path.Combine(directory, "main-crt-on.png"));
            foreach (string id in HomeLayout.Primary) Capture(panels[id], Path.Combine(directory, id + ".png"));
            settings.Crt = false; ApplyAll(); await Task.Delay(150); Capture(this, Path.Combine(directory, "main-crt-off.png"));
            settings.Crt = true; ApplyAll();
            var test = new Dictionary<string, object> { ["mode"] = preview ? "preview" : "native-read-only", ["audioAvailable"] = state.Available, ["volume"] = state.Volume, ["mute"] = state.Muted, ["opticalCount"] = driveSelect.Items.Count };
            await CheckSystemPanel(directory, test);
            var firstClock = panels["clock"]; SetHomeVisible("clock", true); test["clockSingleton"] = ReferenceEquals(firstClock, panels["clock"]);
            UpdateLayout();
            var beforeClose = (firstClock.Parent, Grid.GetRow(firstClock), Grid.GetColumn(firstClock));
            SetHomeVisible("clock", false); SetHomeVisible("clock", true); UpdateLayout();
            test["clockReopen"] = firstClock.IsVisible && Window.GetWindow(firstClock) == this;
            test["clockPositionRestored"] = beforeClose == (firstClock.Parent, Grid.GetRow(firstClock), Grid.GetColumn(firstClock));
            SetHomeVisible("audio", false); SetHomeVisible("audio", true); test["meterReopen"] = leftPeak.IsVisible && panels["audio"].IsAncestorOf(leftPeak);
            SelectSection("audio"); test["navigationFilters"] = panels["audio"].IsVisible && panels["devices"].Visibility == Visibility.Collapsed; SelectSection("local");
            bool LauncherFits()
            {
                UpdateLayout();
                var panel = panels["launcher"];
                var content = new Rect(1, 25, panel.ActualWidth - 2, panel.ActualHeight - 26);
                var buttons = Descendants<Button>(panel.Layout).ToArray();
                var bounds = buttons.Select(b => new Rect(b.TranslatePoint(new Point(), panel), b.RenderSize)).ToArray();
                return buttons.Length == LauncherChecks.Targets.Length + 2 && buttons.All(b => b.IsVisible && b.ActualHeight >= 26)
                    && bounds.All(content.Contains)
                    && bounds.SelectMany((a, i) => bounds.Skip(i + 1).Select(b => !a.IntersectsWith(b))).All(v => v);
            }
            test["launcherHomeButtonsFit"] = LauncherFits();
            test["launcherActions"] = CheckLauncherActions();
            SelectSection("launcher"); test["launcherExpandedButtonsFit"] = LauncherFits();
            Capture(this, Path.Combine(directory, "launcher.png")); SelectSection("local");
            SetHomeVisible("audio", false); var before = PeakSamples; await Task.Delay(300); test["hiddenMeterStopsSampling"] = before == PeakSamples; SetHomeVisible("audio", true); RevealCard("audio");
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
            Width = 1480; Height = 880; SetHomeVisible("audio", true); RevealCard("audio");
            var proc = Process.GetCurrentProcess(); var start = proc.TotalProcessorTime; var watch = Stopwatch.StartNew();
            await Task.Delay(2500); proc.Refresh(); test["meterVisibleCpuPercentOfMachine"] = (proc.TotalProcessorTime - start).TotalMilliseconds / watch.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100; test["workingSetMiB"] = proc.WorkingSet64 / 1048576.0;
            SetHomeVisible("audio", false); start = proc.TotalProcessorTime; watch.Restart(); await Task.Delay(2500); proc.Refresh(); test["meterHiddenCpuPercentOfMachine"] = (proc.TotalProcessorTime - start).TotalMilliseconds / watch.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
            test["peakSamples"] = PeakSamples; test["systemSamples"] = SystemSamples;
            var required = new[] { "clockSingleton", "clockReopen", "clockPositionRestored", "meterReopen", "navigationFilters", "hiddenMeterStopsSampling", "minimizedStopsSystemSampling", "launcherHomeButtonsFit", "launcherExpandedButtonsFit", "launcherScaledButtonsFit", "launcherSmallButtonsFit", "launcherActions" };
            bool passed = required.All(key => test[key] is true) && test["systemPanelPassed"] is true && test["outputListRead"] is true && test["outputButtonFitsPanel"] is true && (!preview || new[] { "consoleScrollbars", "previewVolumeMute", "selectionDoesNotSwitch", "previewOutputSwitch", "previewOutputRestoresSavedLevel" }.All(key => test[key] is true));
            test["passed"] = passed;
            File.WriteAllText(Path.Combine(directory, "ui-checks.json"), JsonSerializer.Serialize(test, new JsonSerializerOptions { WriteIndented = true }));
            Application.Current.Shutdown(passed ? 0 : 1);
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(directory, "capture-error.txt"), ex.ToString()); Application.Current.Shutdown(1); }
    }
    internal static void Capture(FrameworkElement window, string path)
    {
        window.UpdateLayout();
        var visual = window is Window host ? (FrameworkElement)host.Content : window;
        var dpi = VisualTreeHelper.GetDpi(window); var image = new RenderTargetBitmap(Math.Max(1, (int)(visual.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)(visual.ActualHeight * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        if (window is Window) image.Render(visual);
        else
        {
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen()) dc.DrawRectangle(new VisualBrush(visual), null, new Rect(visual.RenderSize));
            image.Render(drawing);
        }
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var file = File.Create(path); encoder.Save(file);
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
            var home = new HomeLayout { Main = ["audio", "audio", "unknown", "clock"], Hidden = ["crt", "crt", "terminal"] };
            home.Normalize();
            Check("homeRepairsInvalidOrder", home.Main.Take(2).SequenceEqual(["audio", "clock"]) && home.Hidden.SequenceEqual(["crt"]) &&
                home.Main.Distinct().Count() == 14 && home.Main.Count == 14);
            Check("homeRefusesInvalidMoves", !home.Move("unknown", "audio") && !home.Move("clock", "missing") &&
                !home.Move("clock", "clock") && home.Main[1] == "clock");
            Check("homeMovesInBothDirections", home.Move("clock", "terminal") && home.Main[^1] == "clock" &&
                home.Move("clock", "audio") && home.Main[0] == "clock" && home.Hidden.SequenceEqual(["crt"]));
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
