using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using CpuInstall = TokuControl.LocalReaderTransport.Installation;
using System.Windows.Media;
using System.Windows.Threading;

namespace TokuControl;

internal sealed class MonitorDeck : StackPanel, IAsyncDisposable
{
    readonly MonitorOptions options;
    readonly Action save;
    readonly bool preview;
    readonly MonitorSampler sampler = new();
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer motion = new() { Interval = TimeSpan.FromMilliseconds(80) };
    readonly Dictionary<string, HomeCard> panels = new();
    readonly Dictionary<string, CheckBox> switches = new();
    internal IReadOnlyDictionary<string, HomeCard> Cards => panels;
    internal event Action? OptionsChanged;
    internal bool Selected(string key) => options.Enabled && choices.First(c => c.Key == key).Get();
    readonly MonitorChart networkChart = new(), gpuChart = new() { Percent = true };
    readonly SecurityGlobe globe;
    readonly AmbientMonitor pipes = new(false);
    readonly TextBlock networkValue = Retro.Label("SAMPLING...", Retro.Green, 12);
    readonly TextBlock networkDetail = Retro.Label("", Retro.Dim, 10);
    readonly TextBlock gpuValue = Retro.Label("SAMPLING...", Retro.Green, 20);
    readonly TextBlock gpuMemory = Retro.Label("", Retro.Cyan, 10);
    readonly TextBlock gpuDetail = Retro.Label("", Retro.Dim, 10);
    readonly TextBlock processDetail = Retro.Label(UiLang.T("CPU / PC全体に対する割合", "CPU / Share of total capacity"), Retro.Dim, 9);
    readonly TextBlock sensorStatus = Retro.Label("", Retro.Amber, 10);
    readonly Button cpuSetup, cpuUpdate;
    readonly TextBlock sensorNote = Retro.Label("", Retro.Dim, 9);
    bool cpuChanging;
    readonly StackPanel processRows = new(), sensorRows = new();
    readonly MonitorTerminal terminal;
    readonly (string Key, string Label, Func<bool> Get, Action<bool> Set)[] choices;
    readonly CheckBox master;
    CancellationTokenSource? pending;
    Task refresh = Task.CompletedTask;
    bool active = true, busy, disposed, changing;
    int generation, demoTick;
    IReadOnlyList<ProcessUsage> processValues = [];
    public bool HasTerminal => terminal.HasSession;
    public bool ConfirmTerminalStop() => terminal.ConfirmStop();
    internal long Samples => sampler.Reads;
    internal long AnimationFrames => globe.Frames + pipes.Frames;
    internal IReadOnlyDictionary<string, CheckBox> Switches => switches;
    internal MonitorTerminal Terminal => terminal;
    internal SecurityGlobe Globe => globe;
    internal void FocusSensors() => panels["sensors"].BringIntoView();
    internal bool PanelVisible(string key) => panels[key].Visibility == Visibility.Visible;

    public MonitorDeck(Settings settings, bool preview, Action save, string directory)
    {
        options = settings.Monitors; this.preview = preview; this.save = save;
        globe = new(settings, directory, preview, save);
        terminal = new(preview);
        choices = [
            ("network", UiLang.T("通信", "Network"), () => options.Network, x => options.Network = x),
            ("processes", UiLang.T("プロセス", "Processes"), () => options.Processes, x => options.Processes = x),
            ("gpu", "GPU", () => options.Gpu, x => options.Gpu = x),
            ("sensors", UiLang.T("温度・ファン", "Sensors"), () => options.Sensors, x => options.Sensors = x),
            ("terminal", UiLang.T("端末", "Terminal"), () => options.Terminal, x => options.Terminal = x),
            ("globe", UiLang.T("地球儀", "Globe"), () => options.Globe, x => options.Globe = x),
            ("pipes", UiLang.T("配線", "Pipes"), () => options.Pipes, x => options.Pipes = x)
        ];
        var toolbar = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
        master = Switch(UiLang.T("モニター表示", "Show deck"), options.Enabled); toolbar.Children.Add(master); switches.Add("enabled", master);
        master.Click += async (_, _) => await ChangeAsync(null, master);
        foreach (var choice in choices)
        {
            var checkbox = Switch(choice.Label, choice.Get()); toolbar.Children.Add(checkbox); switches.Add(choice.Key, checkbox);
            checkbox.Click += async (_, _) => await ChangeAsync(choice.Key, checkbox);
        }
        Children.Add(toolbar);
        Add("network", UiLang.T("NETWORK / TX・RX", "NETWORK / TX · RX"), Retro.Col(networkValue, networkChart, networkDetail,
            Retro.Label(UiLang.T("受信 ■ GREEN   送信 ■ CYAN\n直近120秒 / アクティブなNICの合計", "RX ■ GREEN   TX ■ CYAN\nLast 120 s / All active adapters"), Retro.Dim, 10)));
        var sort = new ComboBox { ItemsSource = new[] { UiLang.T("CPU順", "By CPU"), UiLang.T("RAM順", "By RAM") }, SelectedIndex = options.SortByMemory ? 1 : 0, Width = 85, Height = 24, Margin = new Thickness(3) };
        sort.SelectionChanged += (_, _) => { options.SortByMemory = sort.SelectedIndex == 1; save(); RenderProcesses(); };
        Add("processes", "PROCESSES / TOP 5", Retro.Col(Retro.Row(sort, Retro.Label("CPU %    RAM MiB", Retro.Cyan, 10)), processRows, processDetail));
        Add("gpu", UiLang.T("GPU / ENGINE・MEMORY", "GPU / ENGINE · MEMORY"), Retro.Col(gpuValue, gpuChart, gpuMemory, gpuDetail));
        var sensorHelp = Retro.Button(UiLang.T("取得元", "Sources"), UiLang.T("表示できるセンサーについて", "About available sensors"), () => MessageBox.Show(Window.GetWindow(this),
            UiLang.T("GPU温度・ファン・電力とCPU平均電力は、Windowsと既存のドライバーから対応項目を取得します。CPU電力の初回表示は約6秒後です。\n\nCPU温度は「CPU温度を有効化」で初回だけ管理者の許可を求めます。別アプリは不要です。専用の読み取りサービスと同梱の署名済みHAWKドライバーを計測時に使います。非対応の機種や他社アプリがHAWKを登録済みの場合は温度が出ないことがあります。\n\nCPU温度はAMDのTctl/TdieまたはIntelのPackageです。複数CPUなら最高値を表示します。既存のPC内のLibreHardwareMonitorからの値はLHMと表示します。ファンは制御しません。",
                "Supported GPU metrics and average CPU package power come from Windows and the display driver. Allow about six seconds for the first CPU power reading.\n\nEnable CPU temp requires a one-time administrator confirmation for an on-demand service. It uses the bundled signed HAWK driver while measuring. No separate app is needed. Some devices are unsupported. An existing HAWK service may prevent readings.\n\nCPU temperature is AMD Tctl/Tdie or Intel Package, using the highest value on multiple CPUs. LHM identifies existing local LibreHardwareMonitor data. No fan controls."),
            "SENSORS / LOCAL PC", MessageBoxButton.OK, MessageBoxImage.Information));
        cpuSetup = Retro.Button("", "", () => _ = ChangeCpuAsync());
        cpuUpdate = Retro.Button(UiLang.T("温度計を更新", "Update reader"),
            UiLang.T("再計測できない問題を修正します。更新時に管理者の許可を求めます。",
                "Fix missing CPU temperature after idle. Requires administrator approval for the update."),
            () => _ = ChangeCpuAsync(update: true));
        sensorStatus.Text = UiLang.T("計測中…", "Sampling…");
        sensorStatus.FontSize = 9;
        sensorNote.TextTrimming = TextTrimming.CharacterEllipsis;
        sensorNote.TextWrapping = TextWrapping.NoWrap;
        UpdateCpuLabel();
        var controls = new DockPanel();
        DockPanel.SetDock(cpuSetup, Dock.Left); DockPanel.SetDock(sensorHelp, Dock.Left);
        DockPanel.SetDock(cpuUpdate, Dock.Left);
        controls.Children.Add(cpuUpdate); controls.Children.Add(cpuSetup); controls.Children.Add(sensorHelp); controls.Children.Add(sensorStatus);
        Add("sensors", UiLang.T("SENSORS / 温度・ファン・電力", "SENSORS / TEMP · FAN · POWER"), Retro.Col(controls,
            new ScrollViewer { Content = sensorRows, Height = 126, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, sensorNote));
        pipes.Height = 158; globe.ClipToBounds = pipes.ClipToBounds = true;
        Add("globe", "GLOBE / NETWORK", globe);
        Add("pipes", "PIPES / CIRCUIT", Retro.Col(pipes, Retro.Label("AMBIENT / PROCEDURAL CIRCUIT", Retro.Dim, 10)));
        panels.Add("terminal", new HomeCard("terminal", "TERMINAL / POWERSHELL", terminal));
        IsVisibleChanged += (_, _) => UpdateActivity();
        Loaded += (_, _) => UpdateActivity();
        Unloaded += (_, _) => UpdateActivity();
        poll.Tick += (_, _) => RequestRefresh();
        motion.Tick += (_, _) =>
        {
            if (options.Globe && InViewport(globe)) globe.Step();
            if (options.Pipes && InViewport(pipes)) pipes.Step();
        };
        ApplyOptions();
    }
    void UpdateCpuLabel(SensorResult? result = null)
    {
        var state = preview ? CpuInstall.Missing : CpuTemperatureClient.Inspect();
        bool ready = state == CpuInstall.Ready;
        cpuUpdate.Visibility = ready && CpuTemperatureClient.NeedsIdleFix() ? Visibility.Visible : Visibility.Collapsed;
        cpuUpdate.IsEnabled = !cpuChanging;
        string label = preview ? UiLang.T("CPU温度 / デモ", "CPU temp / Demo")
            : cpuChanging ? UiLang.T("設定中…", "Working…")
            : ready ? UiLang.T("CPU温度の解除", "Remove CPU temp")
            : UiLang.T("CPU温度を有効化", "Enable CPU temp");
        cpuSetup.Content = label;
        AutomationProperties.SetName(cpuSetup, label);
        cpuSetup.IsEnabled = !cpuChanging && !preview && state is CpuInstall.Missing or CpuInstall.Ready;
        cpuSetup.ToolTip = ready ? UiLang.T("専用の読み取りサービスを削除します", "Remove the CPU reader service")
            : UiLang.T("初回のみ管理者の許可を求めます。別アプリは不要です", "One-time admin approval. No separate app required.");
        sensorNote.Text = state switch
        {
            CpuInstall.OtherUser => UiLang.T("CPU温度は別のユーザー用に設定済み", "CPU reader belongs to another account"),
            CpuInstall.Unknown => UiLang.T("CPU温度の設定状態を確認できません", "Cannot check CPU reader setup"),
            _ => result?.CpuNote ?? UiLang.T("約6秒ごとに更新  /  対応項目のみ", "~6 s interval  /  Supported readings")
        };
        sensorNote.Foreground = result?.CpuNote != null ? Retro.Amber : Retro.Dim;
        sensorNote.ToolTip = sensorNote.Text;
    }

    async Task ChangeCpuAsync(bool update = false)
    {
        if (disposed || cpuChanging || preview || !Running || !options.Sensors) return;
        var state = CpuTemperatureClient.Inspect();
        if (state != CpuInstall.Ready && state != CpuInstall.Missing) return;
        if (update && !CpuTemperatureClient.NeedsIdleFix()) return;
        bool remove = !update && state == CpuInstall.Ready;
        cpuChanging = true;
        generation++; pending?.Cancel();
        sensorRows.Children.Clear();
        sensorStatus.Text = "";
        UpdateCpuLabel();
        try
        {
            await refresh;
            if (disposed) return;
            sampler.ResetSensors();
            int code = await CpuTemperatureClient.SetupAsync(remove, update);
            if (disposed) return;
            if (code != 0 && code != 5)
            {
                var message = code switch
                {
                    4 => UiLang.T("既存の登録または設置ファイルと競合しました。別の設定は上書きしません。", "Conflicting service or files. Existing installations are preserved."),
                    6 => UiLang.T("設定用ファイルを確認できません。ZIPを新しいフォルダーにすべて展開してください。", "Cannot verify setup. Extract the full ZIP to a new folder."),
                    _ => UiLang.T("CPU温度の設定を完了できませんでした。", "CPU temperature setup did not complete.")
                };
                MessageBox.Show(Window.GetWindow(this), message, "SENSORS / CPU", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            cpuChanging = false;
            if (!disposed) { UpdateCpuLabel(); UpdateActivity(); }
        }
    }
    static CheckBox Switch(string label, bool value) => new()
    {
        Content = label, IsChecked = value, Foreground = Retro.Text, VerticalContentAlignment = VerticalAlignment.Center,
        Margin = new Thickness(5, 4, 12, 4), FontSize = 11, ToolTip = label + UiLang.T("をON/OFF。設定は自動保存されます", " on/off. Changes are saved automatically.")
    };
    void Add(string key, string title, UIElement content)
    {
        panels.Add(key, new HomeCard(key, title, content) { MinHeight = 225 });
    }
    async Task ChangeAsync(string? key, CheckBox checkbox)
    {
        if (changing) { ApplyOptions(); return; }
        bool enabled = checkbox.IsChecked == true;
        if (!enabled && (key is null or "terminal") && terminal.HasSession)
        {
            if (!terminal.ConfirmStop()) { ApplyOptions(); return; }
            changing = true;
            foreach (var item in switches.Values) item.IsEnabled = false;
            try { await terminal.StopAsync(); }
            finally { changing = false; foreach (var item in switches.Values) item.IsEnabled = true; }
        }
        if (key == null) options.Enabled = enabled;
        else choices.First(c => c.Key == key).Set(enabled);
        generation++; pending?.Cancel();
        if (key is null or "network") networkChart.Clear();
        if (key is null or "gpu") gpuChart.Clear();
        save(); ApplyOptions();
    }
    internal void ApplyOptions()
    {
        master.IsChecked = options.Enabled;
        foreach (var choice in choices) switches[choice.Key].IsChecked = choice.Get();
        OptionsChanged?.Invoke();
        UpdateActivity();
    }
    public void SetActive(bool value) { active = value; UpdateActivity(); }
    bool Running => active && IsLoaded && IsVisible && options.Enabled && !disposed;
    void UpdateActivity()
    {
        if (disposed) return;
        generation++; pending?.Cancel();
        bool running = Running;
        terminal.SetActive(running && options.Terminal);
        globe.SetActive(running && options.Globe);
        if (!preview && (!running || !options.Sensors))
        {
            sensorRows.Children.Clear();
            sensorStatus.Text = UiLang.T("計測中…", "Sampling…");
        }
        if (running && (options.Network || options.Processes || options.Gpu || options.Sensors)) poll.Start(); else poll.Stop();
        if (running && (options.Globe || options.Pipes)) motion.Start(); else motion.Stop();
        RequestRefresh();
    }
    void RequestRefresh()
    {
        if (disposed || busy || cpuChanging) return;
        refresh = RefreshAsync();
    }
    async Task RefreshAsync()
    {
        busy = true;
        int version = generation;
        pending = new(); var cancellation = pending;
        var request = Running ? new MonitorRequest(options.Network, options.Processes, options.Gpu, options.Sensors) : default;
        try
        {
            var result = preview ? Demo() : await Task.Run(() => sampler.ReadAsync(request, cancellation.Token));
            if (!disposed && version == generation && Running) Render(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        { if (!disposed) networkDetail.Text = "MONITOR / " + ex.GetType().Name; }
        finally
        {
            pending = null; cancellation.Dispose(); busy = false;
            if (!disposed && version != generation) _ = Dispatcher.BeginInvoke(RequestRefresh);
        }
    }
    void Render(DeckSnapshot snapshot)
    {
        if (options.Network)
        {
            var n = snapshot.Network;
            networkValue.Text = n is { Ready: true } ? $"↓ {Rate(n.Received)}\n↑ {Rate(n.Sent)}" : snapshot.NetworkError ?? UiLang.T("SAMPLING / 初回計測中", "SAMPLING / First reading");
            networkChart.Add(n is { Ready: true } ? n.Received : null, n is { Ready: true } ? n.Sent : null);
            networkDetail.Text = n is { Ready: true } ? $"{n.Interfaces} NIC / SCALE {Rate(networkChart.Scale)}" : UiLang.T("2秒ごとに更新", "Updates every 2 s");
        }
        if (options.Processes) { processValues = snapshot.Processes; RenderProcesses(); processDetail.Text = snapshot.ProcessError ?? UiLang.T("CPU: PC全体 / RAM: Working set\nアクセス可能なプロセスのみ", "CPU: total / RAM: working set\nAccessible processes only"); }
        if (options.Gpu)
        {
            var gpu = snapshot.Gpu;
            gpuValue.Text = gpu?.Busy is double busyValue ? $"{busyValue:0.0}%" : "N/A";
            gpuChart.Add(gpu?.Busy);
            gpuMemory.Text = (UiLang.En ? $"Local {Memory(gpu?.DedicatedBytes)} / Shared {Memory(gpu?.SharedBytes)}" : $"専用 {Memory(gpu?.DedicatedBytes)} / 共有 {Memory(gpu?.SharedBytes)}");
            gpuDetail.Text = (gpu?.Status ?? UiLang.T("GPUカウンター非対応", "GPU counters unavailable")) + UiLang.T("\nメモリ: 全GPUの使用量合計", "\nMemory: total across GPUs");
        }
        if (options.Sensors && snapshot.Sensors is { } sensors)
        {
            UpdateCpuLabel(sensors);
            sensorStatus.Text = preview ? "DEMO" : sensors.Status;
            sensorStatus.Foreground = sensors.Values.Count == 0 ? Retro.Amber : Retro.Green;
            sensorRows.Children.Clear();
            foreach (var reading in sensors.Values)
            {
                var row = new Grid { Height = 20, ToolTip = $"{reading.Name}  /  {reading.Kind}  {reading.Value}" };
                row.ColumnDefinitions.Add(new());
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                var name = Retro.Label(reading.Name, Retro.Text, 10);
                var value = Retro.Label(reading.Value, reading.Kind switch { "TEMP" => Retro.Amber, "POWER" => Retro.Green, _ => Retro.Cyan }, 12);
                foreach (var text in new[] { name, value })
                {
                    text.TextWrapping = TextWrapping.NoWrap;
                    text.TextTrimming = TextTrimming.CharacterEllipsis;
                }
                name.Margin = value.Margin = new Thickness(3, 1, 3, 1);
                value.MaxWidth = 95;
                Grid.SetColumn(value, 1);
                row.Children.Add(name); row.Children.Add(value);
                sensorRows.Children.Add(row);
            }
            if (sensors.Values.Count == 0)
                sensorRows.Children.Add(Retro.Label(UiLang.T("現在、読み取れるセンサーがありません。\n対応する値が届くと自動で表示します。",
                    "No readings yet. Supported sensors will appear automatically."), Retro.Dim, 11));
        }
    }
    void RenderProcesses()
    {
        processRows.Children.Clear();
        var sorted = options.SortByMemory ? processValues.OrderByDescending(p => p.Bytes) : processValues.OrderByDescending(p => p.Cpu ?? -1).ThenByDescending(p => p.Bytes);
        foreach (var item in sorted.Take(5))
        {
            var row = new Grid { Margin = new Thickness(3, 2, 3, 2), ToolTip = item.Name + " / PID " + item.Id };
            row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new() { Width = new GridLength(47) }); row.ColumnDefinitions.Add(new() { Width = new GridLength(58) });
            var name = Retro.Label(item.Name, Retro.Text, 10); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
            var cpu = Retro.Label(item.Cpu is double value ? value.ToString("0.0", CultureInfo.InvariantCulture) : "--", Retro.Green, 10);
            var ram = Retro.Label((item.Bytes / 1048576d).ToString("0", CultureInfo.InvariantCulture), Retro.Cyan, 10);
            Grid.SetColumn(cpu, 1); Grid.SetColumn(ram, 2); row.Children.Add(name); row.Children.Add(cpu); row.Children.Add(ram); processRows.Children.Add(row);
        }
    }
    static string Rate(double value) => value >= 1048576 ? $"{value / 1048576:0.0} MiB/s" : value >= 1024 ? $"{value / 1024:0.0} KiB/s" : $"{value:0} B/s";
    static string Memory(double? value) => value.HasValue ? $"{value / 1048576:0} MiB" : "N/A";
    static bool InViewport(FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth <= 0) return false;
        DependencyObject? parent = element;
        while ((parent = VisualTreeHelper.GetParent(parent)) != null)
            if (parent is ScrollViewer viewer)
            {
                var bounds = element.TransformToAncestor(viewer).TransformBounds(new Rect(element.RenderSize));
                return bounds.IntersectsWith(new Rect(0, 0, viewer.ViewportWidth, viewer.ViewportHeight));
            }
        return true;
    }
    internal void SeedDemo()
    {
        globe.SeedDemo();
        for (int i = 0; i < 60; i++) Render(Demo());
        for (int i = 0; i < 90; i++) { globe.Step(); pipes.Step(); }
    }
    DeckSnapshot Demo()
    {
        demoTick++;
        double wave = Math.Sin(demoTick * .37);
        return new(new(800000 + 400000 * wave, 190000 + 130000 * Math.Cos(demoTick * .24), 1, true),
            [new(120, "browser", 11.8, 982 * 1048576L), new(240, "editor", 4.3, 420 * 1048576L), new(360, "TokuControl", 1.2, 96 * 1048576L), new(480, "explorer", .6, 88 * 1048576L), new(600, "audiodg", .2, 24 * 1048576L)],
            new(28 + 16 * wave, 640 * 1048576d, 128 * 1048576d, "DEMO / BUSIEST ENGINE"),
            CpuTemperatureClient.WithReading(new(GpuSensorSource.Format("AMD", default, new(46, 58, 820, 34, null))
                .Concat(CpuPackagePower.Packages([("RAPL_Package0_PKG", 24200)])).ToArray(), "DEMO / SIMULATED SENSORS"), 52500));
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true; generation++; poll.Stop(); motion.Stop(); pending?.Cancel();
        await refresh;
        await terminal.StopAsync();
        await globe.DisposeAsync();
        sampler.Dispose();
    }
}
