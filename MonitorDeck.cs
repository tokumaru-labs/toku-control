using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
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
    readonly WrapPanel cards = new();
    readonly Dictionary<string, Border> panels = new();
    readonly Dictionary<string, CheckBox> switches = new();
    readonly StackPanel body = new();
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
    internal bool PanelVisible(string key) => panels[key].Visibility == Visibility.Visible;

    public MonitorDeck(Settings settings, bool preview, Action save, string directory)
    {
        options = settings.Monitors; this.preview = preview; this.save = save;
        globe = new(settings, directory, preview);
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
        master = Switch(UiLang.T("下段を表示", "Show deck"), options.Enabled); toolbar.Children.Add(master); switches.Add("enabled", master);
        master.Click += async (_, _) => await ChangeAsync(null, master);
        foreach (var choice in choices)
        {
            var checkbox = Switch(choice.Label, choice.Get()); toolbar.Children.Add(checkbox); switches.Add(choice.Key, checkbox);
            checkbox.Click += async (_, _) => await ChangeAsync(choice.Key, checkbox);
        }
        Children.Add(Retro.Box(preview ? UiLang.T("MONITOR DECK / DEMO / ON・OFF", "MONITOR DECK / DEMO / ON/OFF") : UiLang.T("MONITOR DECK / ON・OFF", "MONITOR DECK / ON/OFF"), toolbar));
        Add("network", UiLang.T("NETWORK / TX・RX", "NETWORK / TX · RX"), Retro.Col(networkValue, networkChart, networkDetail,
            Retro.Label(UiLang.T("受信 ■ GREEN   送信 ■ CYAN\n直近120秒 / アクティブなNICの合計", "RX ■ GREEN   TX ■ CYAN\nLast 120 s / All active adapters"), Retro.Dim, 10)));
        var sort = new ComboBox { ItemsSource = new[] { UiLang.T("CPU順", "By CPU"), UiLang.T("RAM順", "By RAM") }, SelectedIndex = options.SortByMemory ? 1 : 0, Width = 85, Height = 24, Margin = new Thickness(3) };
        sort.SelectionChanged += (_, _) => { options.SortByMemory = sort.SelectedIndex == 1; save(); RenderProcesses(); };
        Add("processes", "PROCESSES / TOP 5", Retro.Col(Retro.Row(sort, Retro.Label("CPU %    RAM MiB", Retro.Cyan, 10)), processRows, processDetail));
        Add("gpu", UiLang.T("GPU / ENGINE・MEMORY", "GPU / ENGINE · MEMORY"), Retro.Col(gpuValue, gpuChart, gpuMemory, gpuDetail));
        var sensorHelp = Retro.Button(UiLang.T("接続方法", "Setup"), UiLang.T("LibreHardwareMonitorのローカル連携について", "Connect to LibreHardwareMonitor locally"), () => MessageBox.Show(Window.GetWindow(this),
            UiLang.T("LibreHardwareMonitorの Options → Remote Web Server で、IPを127.0.0.1、ポートを8085に設定して Run をONにしてください。\n\nローカル接続から温度・ファン回転数・電力を読み取ります。\n対応するセンサーだけ表示します。Toku Controlはドライバーの導入やファンの操作を行いません。", "In LibreHardwareMonitor, open Options → Remote Web Server. Set IP to 127.0.0.1 and port to 8085, then turn on Run.\n\nToku Control reads supported temperature, fan speed and power sensors locally. It does not install drivers or control fans."),
            "SENSORS / LOCAL CONNECTION", MessageBoxButton.OK, MessageBoxImage.Information));
        Add("sensors", UiLang.T("SENSORS / TEMP・FAN・POWER", "SENSORS / TEMP · FAN · POWER"), Retro.Col(Retro.Row(sensorHelp, sensorStatus),
            new ScrollViewer { Content = sensorRows, Height = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Retro.Label("LibreHardwareMonitor / 127.0.0.1:8085", Retro.Dim, 9)));
        pipes.Height = 158; globe.ClipToBounds = pipes.ClipToBounds = true;
        Add("globe", "GLOBE / INBOUND EVENTS", globe);
        Add("pipes", "PIPES / CIRCUIT", Retro.Col(pipes, Retro.Label("AMBIENT / PROCEDURAL CIRCUIT", Retro.Dim, 10)));
        body.Children.Add(cards);
        panels.Add("terminal", Retro.Box("TERMINAL / POWERSHELL", terminal)); body.Children.Add(panels["terminal"]);
        Children.Add(body);
        SizeChanged += (_, _) => ResizeCards();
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
    static CheckBox Switch(string label, bool value) => new()
    {
        Content = label, IsChecked = value, Foreground = Retro.Text, VerticalContentAlignment = VerticalAlignment.Center,
        Margin = new Thickness(5, 4, 12, 4), FontSize = 11, ToolTip = label + UiLang.T("をON/OFF。設定は自動保存されます", " on/off. Changes are saved automatically.")
    };
    void Add(string key, string title, UIElement content)
    {
        var panel = Retro.Box(title, content); panel.Height = 225;
        panels.Add(key, panel); cards.Children.Add(panel);
    }
    void ResizeCards()
    {
        double width = Math.Max(0, ActualWidth);
        int columns = width >= 760 ? 3 : width >= 490 ? 2 : 1;
        foreach (Border panel in cards.Children) panel.Width = Math.Max(230, Math.Floor(width / columns) - 8);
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
        foreach (var choice in choices)
        {
            switches[choice.Key].IsChecked = choice.Get();
            panels[choice.Key].Visibility = choice.Get() ? Visibility.Visible : Visibility.Collapsed;
        }
        body.Visibility = options.Enabled ? Visibility.Visible : Visibility.Collapsed;
        ResizeCards(); UpdateActivity();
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
        if (running && (options.Network || options.Processes || options.Gpu || options.Sensors)) poll.Start(); else poll.Stop();
        if (running && (options.Globe || options.Pipes)) motion.Start(); else motion.Stop();
        RequestRefresh();
    }
    void RequestRefresh()
    {
        if (disposed || busy) return;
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
            sensorStatus.Text = sensors.Status;
            sensorRows.Children.Clear();
            foreach (var reading in sensors.Values)
                sensorRows.Children.Add(Retro.Label($"{reading.Kind} {reading.Value}  {reading.Name}", reading.Kind == "TEMP" ? Retro.Amber : Retro.Cyan, 10));
            if (sensors.Values.Count == 0) sensorRows.Children.Add(Retro.Label(UiLang.T("「接続方法」から連携を設定できます。\n温度・ファン・電力は対応機種のみ表示。", "Select Setup to connect.\nSensor data depends on hardware."), Retro.Dim, 11));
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
            new([new("CPU / Package", "52 °C", "TEMP"), new("GPU / Core", "46 °C", "TEMP"), new("Mainboard / Fan", "820 RPM", "FAN"), new("CPU / Package", "24 W", "POWER")], "DEMO / SIMULATED SENSORS"));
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
