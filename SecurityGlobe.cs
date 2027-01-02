using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Threading;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    internal void OpenGlobe()
    {
        settings.Monitors.Enabled = settings.Monitors.Globe = true;
        monitorDeck.ApplyOptions();
        SelectSection("monitors");
        Dispatcher.InvokeAsync(() =>
        {
            if (shuttingDown || monitorClosing || !IsVisible) return;
            monitorDeck.Globe.Open();
            _ = monitorDeck.Globe.RefreshAsync();
        }, DispatcherPriority.ContextIdle);
    }
}

internal sealed partial class SecurityGlobe : StackPanel, IAsyncDisposable
{
    readonly Settings settings;
    readonly bool preview;
    readonly Action save;
    readonly TextBlock hint = Retro.Label("", Retro.Dim, 9);
    internal bool Connections => settings.Monitors.GlobeConnections;
    readonly GlobeGeoStore geo;
    readonly AmbientMonitor map = new(true) { Height = 118 };
    readonly TextBlock status = Retro.Label("", Retro.Dim, 10);
    readonly Button read;
    readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    CancellationTokenSource? pending;
    Task operation = Task.CompletedTask;
    bool active, closed, busy;
    GlobeWindow? window;
    GlobeRead snapshot = new([], UiLang.T("未取得", "Not read"), false);
    IReadOnlyList<GlobePeer> peers = [];
    public long Frames => map.Frames;
    internal IReadOnlyList<GlobePeer> Peers => peers;
    internal string Status => status.Text;
    internal event Action? Changed;
    internal bool AutoRefresh { get; set; }
    internal bool Busy => busy;
    internal bool Preview => preview;
    internal bool Configuring { get; private set; }
    internal LocalReaderTransport.Installation Installation { get; private set; }
    internal GlobeLocations Locations { get; private set; } = new([], GeoStatus.Unchecked);
    internal string GeoSummary => preview ? UiLang.T("デモ位置", "Demo locations") : Locations.Status switch
    {
        GeoStatus.Ready => UiLang.T("利用可", "Ready") + $"  /  DB-IP  {Locations.Build:yyyy-MM-dd}",
        GeoStatus.Missing => UiLang.T("未取得  /  地域の表示には地理データを取得してください", "Missing  /  Download for offline lookups"),
        GeoStatus.Invalid => UiLang.T("読取エラー  /  再取得してください", "Unreadable  /  Download again"),
        _ => UiLang.T("未確認", "Not checked")
    };
    internal string SetupMessage { get; private set; } = "";
    internal GlobeRead Snapshot => snapshot;
    public SecurityGlobe(Settings settings, string directory, bool preview, Action save)
    {
        this.settings = settings; this.preview = preview; this.save = save; geo = new(directory);
        if (!preview && !Connections) Installation = GlobeReaderClient.Inspect();
        read = Retro.Button("", "", () => _ = RefreshAsync());
        Children.Add(Retro.Row(read, Retro.Button(UiLang.T("詳細 / 切替", "Details / Mode"),
            UiLang.T("通信先と遮断・失敗の記録を切り替える", "Switch between connections and security events"), () => Open())));
        map.PeerSelected += peer => Open(peer.Address);
        Children.Add(map); Children.Add(status); Children.Add(hint);
        UpdateModeLabels();
        refreshTimer.Tick += (_, _) => { if (active && AutoRefresh) _ = RefreshAsync(); };
    }
    void UpdateModeLabels()
    {
        var action = Connections ? UiLang.T("通信先を更新", "Refresh TCP") : UiLang.T("記録を読む", "Read log");
        read.Content = action;
        AutomationProperties.SetName(read, action);
        read.ToolTip = Connections ? UiLang.T("このPCの接続中のTCP通信を読み取る", "Read established TCP connections on this PC")
            : UiLang.T("直近24時間の受信遮断・ネットワークログオン失敗を読む", "Read inbound blocks and failed network logons");
        hint.Text = Connections ? UiLang.T("水色  /  接続中のTCP通信", "Cyan  /  Established TCP")
            : UiLang.T("黄  受信遮断  /  赤  ログオン失敗", "Yellow  Blocks  /  Red  Failed logons");
        status.Text = UiLang.T("未取得", "Not read") + "  /  " + action;
    }

    internal Task SelectModeAsync(bool connections)
    {
        if (busy || closed || !active || Connections == connections) return operation;
        settings.Monitors.GlobeConnections = connections;
        // Drop the old list, hit targets and selection before waiting for I/O.
        snapshot = new([], UiLang.T("未取得", "Not read"), false);
        Locations = Locations with { Peers = [] };
        peers = [];
        mapHasLocations = false;
        map.SetPeers(peers);
        SetupMessage = "";
        UpdateModeLabels();
        save();
        return RefreshAsync();
    }

    public void Step() => map.Step();
    public void SetActive(bool value)
    {
        active = value && !closed;
        if (active) refreshTimer.Start();
        else { refreshTimer.Stop(); pending?.Cancel(); window?.Close(); }
    }
    internal void Open(string? address = null)
    {
        if (window != null) { window.Activate(); if (address != null) window.SelectPeer(address); return; }
        window = new(this, settings) { Owner = Window.GetWindow(this) };
        window.Closed += (_, _) => { window = null; AutoRefresh = false; };
        window.Show();
        if (address != null) window.SelectPeer(address);
    }
    public Task RefreshAsync()
    {
        if (busy || closed || !active) return operation;
        return operation = ReadCoreAsync();
    }
    internal async Task CheckGeoAsync()
    {
        if (preview || closed || busy || Locations.Status != GeoStatus.Unchecked) return;
        var check = await Task.Run(() => geo.Locate([]));
        if (closed || busy || Locations.Status != GeoStatus.Unchecked) return;
        Locations = check;
        Changed?.Invoke();
    }

    internal Task ConfigureAsync()
    {
        if (Connections || preview || closed || busy || !active || window == null ||
            Installation is not (LocalReaderTransport.Installation.Ready or LocalReaderTransport.Installation.Missing)) return operation;
        return operation = ConfigureCoreAsync();
    }
    async Task ConfigureCoreAsync()
    {
        bool remove = Installation == LocalReaderTransport.Installation.Ready;
        busy = Configuring = true; read.IsEnabled = false; AutoRefresh = false;
        SetupMessage = UiLang.T("Windowsの確認を待っています…", "Waiting for Windows approval…");
        Changed?.Invoke();
        int code;
        try
        {
            code = await GlobeReaderClient.SetupAsync(remove);
            Installation = GlobeReaderClient.Inspect();
            SetupMessage = code switch
            {
                0 when remove => UiLang.T("専用リーダーを解除しました。", "Reader removed."),
                0 => UiLang.T("リーダーを登録しました。読み取りを確認します。", "Reader registered. Checking log access."),
                5 => UiLang.T("設定をキャンセルしました。", "Setup cancelled."),
                6 => UiLang.T("同梱のリーダーを確認できません。配布ファイルを確認してください。", "Could not verify the bundled reader. Check the package."),
                _ => UiLang.T("設定を完了できませんでした。", "Setup did not finish.") + $" ({code})"
            };
            if (code == 0 && remove)
            {
                snapshot = new([], UiLang.T("未取得", "Not read"), false);
                Locations = Locations with { Peers = [] }; peers = []; Render();
            }
        }
        finally { busy = Configuring = false; read.IsEnabled = true; Changed?.Invoke(); }
        if (code == 0 && !remove && !closed && active && window != null) await ReadCoreAsync();
    }

    async Task ReadCoreAsync()
    {
        busy = true; read.IsEnabled = false;
        pending = new(); var token = pending.Token;
        bool connections = Connections;
        status.Text = connections ? UiLang.T("TCP接続を確認中…", "Reading TCP connections…")
            : UiLang.T("READING / 直近24時間", "READING / Last 24h");
        Changed?.Invoke();
        try
        {
            if (preview) { SeedDemo(); return; }
            if (!connections) Installation = GlobeReaderClient.Inspect();
            SetupMessage = "";
            var next = connections
                ? await Task.Run(() => GlobeConnections.Read(token), token)
                : await GlobeEvidence.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            var located = await Task.Run(() => geo.Locate(next.Events), token);
            token.ThrowIfCancellationRequested();
            snapshot = next; Locations = located; peers = located.Peers; Render();
        }
        catch (OperationCanceledException) { status.Text = UiLang.T("中止 / 前回の記録を保持", "Cancelled / Previous records kept"); }
        finally { pending?.Dispose(); pending = null; busy = false; read.IsEnabled = true; Changed?.Invoke(); }
    }
    internal Task DownloadAsync()
    {
        if (busy || closed || !active || preview) return operation;
        return operation = DownloadCoreAsync();
    }
    async Task DownloadCoreAsync()
    {
        busy = true; read.IsEnabled = false; pending = new(); var token = pending.Token;
        try
        {
            status.Text = UiLang.T("地理データを取得中…", "Getting location data…"); Changed?.Invoke();
            await geo.DownloadAsync(new Progress<int>(value => { if (!closed && !token.IsCancellationRequested && busy) { status.Text = (UiLang.En ? $"Location data {value}%" : $"地理データ {value}%"); Changed?.Invoke(); } }), token);
            var located = await Task.Run(() => geo.Locate(snapshot.Events), token);
            token.ThrowIfCancellationRequested();
            Locations = located; peers = located.Peers; Render();
        }
        catch (OperationCanceledException) { status.Text = UiLang.T("ダウンロード中止 / 既存データを保持", "Cancelled / Existing data kept"); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or MaxMind.Db.InvalidDatabaseException or InvalidDataException or InvalidOperationException or FormatException or OverflowException or InvalidCastException or ArgumentException or IndexOutOfRangeException)
        { status.Text = UiLang.T("地理データ取得失敗 / ", "Location download failed / ") + ex.GetType().Name; }
        finally { pending?.Dispose(); pending = null; busy = false; read.IsEnabled = true; Changed?.Invoke(); }
    }
    bool mapHasLocations;
    internal void Cancel() => pending?.Cancel();
    void Render()
    {
        if (!mapHasLocations && peers.FirstOrDefault(p => p.Location != null)?.Location is { } first)
            map.FocusLongitude(first.Longitude);
        mapHasLocations = peers.Any(p => p.Location != null);
        map.SetPeers(peers);
        status.Text = snapshot.Status == UiLang.T("未取得", "Not read") ? snapshot.Status + "  /  " + read.Content
            : snapshot.NeedsAccess ? UiLang.T("ログ読取 / 詳細から初回設定", "Log access / Set up in Details")
            : !snapshot.Available ? UiLang.T("取得不可 / 詳細で理由を確認", "Unavailable / See details")
            : snapshot.Partial ? (UiLang.En ? $"{peers.Count} IPs / Partial · See details" : $"{peers.Count} IP / 取得範囲が不完全・詳細へ")
            : peers.Count == 0 ? UiLang.T("該当記録なし / 安全の判定ではありません", "No matches / Safety unknown")
            : (UiLang.En ? $"{peers.Count} IPs / {snapshot.Events.Count} events / {peers.Count(p => p.Location != null)} located" : $"{peers.Count} IP / {snapshot.Events.Count} 記録 / 地域 {peers.Count(p => p.Location != null)} 件");
        if (Connections && snapshot.Available)
        {
            int marked = peers.Count(p => p.Location != null);
            status.Text = (peers.Count == 0 ? UiLang.T("該当するTCP接続なし", "No matching TCP connections")
                : UiLang.T($"{peers.Count} IP  /  {snapshot.Events.Count} 接続  /  地域 {marked} 件",
                    $"{peers.Count} IPs  /  {snapshot.Events.Count} TCP  /  {marked} located"))
                + (snapshot.Partial ? UiLang.T("  /  一部のみ", "  /  Partial") : "");
        }
        if (preview) status.Text = Connections ? UiLang.T("DEMO / 架空のTCP接続", "DEMO / Sample TCP connections")
            : UiLang.T("DEMO / 架空の記録・位置", "DEMO / Sample events and locations");
        Changed?.Invoke();
    }
    internal void SeedDemo()
    {
        if (!preview) return;
        var time = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.FromHours(9));
        if (Connections)
        {
            GlobeEvent[] sample = [
                new(null, time, "192.0.2.20", "TCP", "", 443), new(null, time, "192.0.2.20", "TCP", "", 443),
                new(null, time, "192.0.2.20", "TCP", "", 8443), new(null, time, "198.51.100.33", "TCP", "", 80),
                new(null, time, "203.0.113.18", "TCP", "", 443), new(null, time, "192.168.1.2", "TCP", "", 443)
            ];
            snapshot = new(sample, UiLang.T("DEMO / 架空の通信先", "DEMO / Fictional peers"), true);
            GlobeLocation[] demoPlaces = [new(35, 139, "DEMO A", "Tokyo"), new(1, 104, "DEMO B", "Singapore"), new(-34, 151, "DEMO C", "Sydney")];
            peers = GlobeEvidence.Group(sample, _ => null).Select((peer, index) =>
                peer.Address.StartsWith("192.168.", StringComparison.Ordinal) ? peer
                    : peer with { Location = demoPlaces[peer.Address == "192.0.2.20" ? 0 : peer.Address == "198.51.100.33" ? 1 : 2] }).ToArray();
            Render();
            return;
        }
        GlobeEvent[] events = [new(1, time, "192.0.2.10", UiLang.T("受信接続を遮断 (5157)", "Inbound connection blocked (5157)"), "DEMO / Local port 3389"),
            new(2, time.AddMinutes(2), "198.51.100.20", UiLang.T("ログオン失敗 (4625)", "Failed logon (4625)"), "DEMO / Logon type 10")];
        snapshot = new(events, UiLang.T("DEMO / 架空の記録。実際の攻撃ではありません。", "DEMO / Fictional events, no actual attack."), true);
        peers = [new(events[0].Address, 1, time, events[0].Reason, new(36, 138, "DEMO A", UiLang.T("架空の位置", "Sample location")), [events[0]]),
            new(events[1].Address, 1, time.AddMinutes(2), events[1].Reason, new(50, 12, "DEMO B", UiLang.T("架空の位置", "Sample location")), [events[1]])];
        map.FocusLongitude(90); Render();
    }
    public async ValueTask DisposeAsync()
    {
        if (closed) return; closed = true; refreshTimer.Stop(); pending?.Cancel(); window?.Close();
        await operation;
    }
}

internal sealed partial class GlobeWindow : RetroWindow
{
    readonly SecurityGlobe source;
    readonly AmbientMonitor globe = new(true) { Height = 290, MinWidth = 280 };
    readonly ListBox list = new() { Background = Retro.Background, Foreground = Retro.Text, BorderBrush = Retro.Border, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock status = Retro.Label("", Retro.Cyan, 11), detail = Retro.Label(UiLang.T("接続元を選ぶと記録の根拠を表示します。", "Select a source to see the underlying events."), Retro.Text, 11);
    readonly Button read, download, cancel, setup, connectionsTab, auditTab;
    readonly TextBlock legend = Retro.Label("", Retro.Text, 11), footnote = Retro.Label("", Retro.Dim, 11);
    readonly TextBlock listTitle = Retro.Label("", Retro.Cyan, 12);
    bool? shownConnections;
    readonly CheckBox auto;
    readonly TextBlock logState = Retro.Label("", Retro.Text, 11), geoState = Retro.Label("", Retro.Green, 11),
        setupInfo = Retro.Label("", Retro.Amber, 11);
    readonly DispatcherTimer motion = new() { Interval = TimeSpan.FromMilliseconds(80) };
    IReadOnlyList<GlobePeer>? shown;
    public GlobeWindow(SecurityGlobe source, Settings settings) : base("globe", "GLOBE / NETWORK", 980, 720, true)
    {
        this.source = source;
        Retro.UseConsoleScrollBars(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(980, SystemParameters.WorkArea.Width); Height = Math.Min(720, SystemParameters.WorkArea.Height);
        read = Retro.Button(UiLang.T("記録を読む", "Read log"), UiLang.T("Securityログの4625と5157を読み取る", "Read Security log events 4625 and 5157"), () => _ = source.RefreshAsync());
        download = Retro.Button(UiLang.T("地理データを取得", "Get location data"), UiLang.T("DB-IPの公開地理データをダウンロード。接続元IPは送信しません", "Download the public DB-IP database. Source IPs stay on this PC."), () =>
        {
            if (MessageBox.Show(this, UiLang.T("DB-IPの地理データをダウンロードします。\n通信量は約60MB、保存先では約120MB使います。\n取得後はPC内で照合し、接続元IPは外部に送信しません。\n\nDB-IP / CC BY 4.0。取得しますか？", "Download DB-IP location data?\nAbout 60 MB to download and 120 MB on disk.\nIP lookups run locally. Source IPs are never sent out.\n\nDB-IP / CC BY 4.0"), UiLang.T("地理データ", "Location data"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                _ = source.DownloadAsync();
        });
        cancel = Retro.Button(UiLang.T("中止", "Cancel"), UiLang.T("現在の読み取り・ダウンロードを中止", "Cancel the current read or download"), source.Cancel);
        setup = Retro.Button("", UiLang.T("専用リーダーを設定・解除するときだけ管理者の許可を求めます。", "Windows approval is needed only for setup and removal."), () => _ = source.ConfigureAsync());
        setup.Foreground = Retro.Amber;
        auto = new CheckBox { Content = UiLang.T("30秒ごとに読む", "Read every 30 s"), Foreground = Retro.Text, Margin = new Thickness(8), IsChecked = source.AutoRefresh };
        auto.Click += (_, _) => { source.AutoRefresh = auto.IsChecked == true; if (source.AutoRefresh) _ = source.RefreshAsync(); };
        connectionsTab = Retro.Button(UiLang.T("通信先 (TCP)", "Connections (TCP)"),
            UiLang.T("接続中の通信相手を取得します。管理者権限は不要です。", "Show established TCP peers. No administrator access required."),
            () => _ = source.SelectModeAsync(true));
        auditTab = Retro.Button(UiLang.T("遮断・失敗", "Blocks / Failures"),
            UiLang.T("Windowsに記録された受信遮断とログオン失敗を読み取ります。", "Read blocked inbound connections and failed network logons."),
            () => _ = source.SelectModeAsync(false));
        foreach (var tab in new[] { connectionsTab, auditTab })
        {
            tab.MinWidth = 146; tab.MinHeight = 32; tab.FontWeight = FontWeights.Bold;
        }
        var modes = new WrapPanel { Children = { connectionsTab, auditTab, status } };
        status.Margin = new Thickness(14, 4, 4, 4);
        var header = Retro.Col(modes, new WrapPanel { Children = { read, setup, download, cancel, auto } },
            new WrapPanel { Children = { logState, geoState } }, setupInfo, legend);
        logState.Margin = new Thickness(3, 4, 20, 3);
        header.Margin = new Thickness(10); DockPanel.SetDock(header, Dock.Top); Layout.Children.Add(header);
        var foot = Retro.Col(footnote,
            Retro.Button("IP Geolocation by DB-IP / CC BY 4.0", UiLang.T("地理データの提供元をブラウザーで開く", "Open the location data provider's site in your browser"), () =>
            {
                try { using var p = Process.Start(new ProcessStartInfo("https://db-ip.com/db/download/ip-to-city-lite") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { Footer.Text = UiLang.T("ブラウザーを開けませんでした", "Could not open the browser."); }
            }));
        foot.Margin = new Thickness(10); DockPanel.SetDock(foot, Dock.Bottom); Layout.Children.Add(foot);
        var columns = new Grid { Margin = new Thickness(10, 0, 10, 0) };
        columns.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); columns.ColumnDefinitions.Add(new() { Width = new GridLength(1.15, GridUnitType.Star) });
        var left = new DockPanel(); DockPanel.SetDock(globe, Dock.Top); left.Children.Add(globe);
        left.Children.Add(new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); columns.Children.Add(left);
        var right = new DockPanel();
        listTitle.Padding = new Thickness(8, 5, 8, 5);
        listTitle.Background = Retro.Brush("#0A1530");
        listTitle.Margin = new Thickness(0);
        DockPanel.SetDock(listTitle, Dock.Top); right.Children.Add(listTitle);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        right.Children.Add(list); Grid.SetColumn(right, 1); columns.Children.Add(right); Layout.Children.Add(columns);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: GlobePeer peer }) return;
            if (peer.Location is { } location) globe.FocusLongitude(location.Longitude);
            if (peer.IsConnection)
            {
                string where = peer.Location is { } pos ? pos.Country + " / " + pos.City + UiLang.T("（推定）", " (estimated)")
                    : UiLang.T("地域不明・ローカルIP・未照合", "Unknown, local or not checked");
                detail.Text = peer.Address + "\n" + where + "\n\n" +
                    UiLang.T($"TCP  /  {peer.Count} 接続", $"TCP  /  {peer.Count} connections") + "\n" +
                    UiLang.T("相手ポート  ", "Remote ports  ") + GlobeConnections.Ports(peer) + "\n" +
                    UiLang.T("取得時刻  ", "Snapshot  ") + peer.LastSeen.ToLocalTime().ToString("HH:mm:ss");
                return;
            }
            detail.Text = peer.Address + "\n" + (peer.Location is { } l ? l.Country + " / " + l.City + UiLang.T("（推定）", " (estimated)") : UiLang.T("地域不明・ローカルIP・未照合", "Unknown, local or not checked")) + "\n" +
                string.Join("\n", peer.Events.Take(4).Select(e => $"{e.Time.ToLocalTime():MM/dd HH:mm:ss} / ID {e.RecordId}\n{e.Reason}\n{e.Detail}"));
        };
        globe.PeerSelected += peer => SelectPeer(peer.Address);
        source.Changed += Render;
        motion.Tick += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized && list.SelectedItem == null) globe.Step(); };
        Loaded += async (_, _) => { motion.Start(); await source.CheckGeoAsync(); };
        Closed += (_, _) => { motion.Stop(); source.Changed -= Render; source.Cancel(); };
        Apply(settings); Render();
    }
    internal void SelectPeer(string address)
    {
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(item => item.Tag is GlobePeer peer && peer.Address == address);
        if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
    }
    void ShowMode(bool tcp)
    {
        void Tab(Button button, bool current, System.Windows.Media.Brush color)
        {
            button.Background = current ? Retro.Brush("#10253B") : Retro.Background;
            button.Foreground = current ? color : Retro.Text;
            button.BorderBrush = current ? color : Retro.Border;
            button.IsEnabled = !source.Busy;
            AutomationProperties.SetItemStatus(button, current ? UiLang.T("選択中", "Selected") : "");
        }
        Tab(connectionsTab, tcp, Retro.Cyan);
        Tab(auditTab, !tcp, Retro.Amber);
        string caption = tcp ? UiLang.T("通信先を更新", "Refresh TCP") : UiLang.T("記録を読む", "Read log");
        read.Content = caption;
        AutomationProperties.SetName(read, caption);
        read.ToolTip = tcp ? UiLang.T("現在のTCP接続を再取得", "Refresh established TCP peers")
            : UiLang.T("Securityログの4625と5157を読み取る", "Read Security log events 4625 and 5157");
        legend.Foreground = tcp ? Retro.Cyan : Retro.Amber;
        legend.Text = tcp ? UiLang.T("水色  接続中のTCP通信  /  数字は同じIPへの接続数。地域を特定できない相手は一覧にだけ表示します。",
            "Cyan  Established TCP peers. Counts are connections per IP. Peers without locations appear only in the list.")
            : UiLang.T("黄  受信接続の遮断  /  赤  ネットワークログオン失敗。接続元から攻撃者の身元は特定できません。",
            "Yellow  Blocked inbound connections. Red  Failed network logons. Source IPs do not identify attackers.");
        footnote.Text = UiLang.T("地域はIPからの推定です。VPNや中継サーバーの所在地が表示される場合があります。\n",
            "Locations are estimates. VPNs and proxies can change the location shown.\n") +
            (tcp ? UiLang.T("取得時点の接続相手です。通信の方向・閲覧したサイトは特定できません。UDP・QUICは対象外です。",
                "A snapshot of connected peers. Direction and visited sites are unknown. UDP and QUIC are excluded.")
                : UiLang.T("該当記録がなくても安全とは限りません。監査設定や保存期間、ルーターでの遮断により記録が残らない場合があります。",
                "An empty result does not establish safety. Auditing, retention or a router may limit records."));
        Footer.Text = tcp ? UiLang.T("TCP  /  取得時点・最大1,000接続  /  IP照合はオフライン", "TCP  /  Snapshot · Up to 1,000 connections  /  Offline IP lookups")
            : UiLang.T("WINDOWS SECURITY LOG  /  直近24時間・最大1,000記録  /  IP照合はオフライン", "WINDOWS SECURITY LOG  /  Last 24h · Up to 1,000 events  /  Offline IP lookups");
    }

    void Render()
    {
        bool tcp = source.Connections;
        ShowMode(tcp);
        var installed = source.Installation;
        bool own = installed == LocalReaderTransport.Installation.Ready;
        status.Text = source.Snapshot.NeedsAccess && !source.Busy && source.SetupMessage.Length == 0
            ? UiLang.T("ログの読み取りには初回設定が必要です", "One-time setup required for log access") : source.Status;
        logState.Text = (tcp ? "TCP   /   " : "SECURITY LOG   /   ") + source.Snapshot.Status;
        logState.Foreground = source.Snapshot.Available && !source.Snapshot.Partial ? Retro.Green : Retro.Amber;
        geoState.Text = UiLang.T("地理データ", "GEO DATA") + "   /   " + source.GeoSummary;
        geoState.Foreground = source.Locations.Status == GeoStatus.Invalid ? Retro.Amber :
            source.Locations.Status == GeoStatus.Ready ? Retro.Green : Retro.Text;
        var setupText = own ? UiLang.T("リーダー解除…", "Remove reader…") : UiLang.T("初回設定…", "Set up reader…");
        setup.Content = setupText; AutomationProperties.SetName(setup, setupText);
        setup.Visibility = tcp || source.Preview || (!own && !source.Snapshot.NeedsAccess) ? Visibility.Collapsed : Visibility.Visible;
        setup.IsEnabled = !tcp && !source.Busy && (own || installed == LocalReaderTransport.Installation.Missing);
        setupInfo.Text = source.SetupMessage.Length > 0 ? source.SetupMessage :
            own ? UiLang.T("専用リーダー登録済み  /  必要時のみ起動", "Reader registered  /  On demand") :
            !source.Snapshot.NeedsAccess ? "" :
            installed == LocalReaderTransport.Installation.OtherUser ? UiLang.T("別のユーザー用に設定済みです。", "Reader belongs to a different user.") :
            installed == LocalReaderTransport.Installation.Unknown ? UiLang.T("設定状態を確認できません。", "Could not check reader configuration.") :
            UiLang.T("初回のみ管理者の許可が必要です。専用サービスが必要なときだけ起動します。", "One-time Windows approval installs an on-demand reader.");
        setupInfo.Visibility = tcp || setupInfo.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        string geoText = source.Locations.Status == GeoStatus.Ready ? UiLang.T("地理データを更新", "Update location data") :
            UiLang.T("地理データを取得", "Get location data");
        download.Content = geoText; AutomationProperties.SetName(download, geoText);
        read.IsEnabled = !source.Busy; download.IsEnabled = !source.Busy && !source.Preview;
        cancel.IsEnabled = source.Busy && !source.Configuring;
        auto.IsEnabled = !source.Configuring;
        auto.IsChecked = source.AutoRefresh;
        // Array.Empty is shared by "not read", access denied and zero matches.
        // The detail text must still change when the result has no peers.
        if (shownConnections == tcp && shown is { Count: > 0 } && ReferenceEquals(shown, source.Peers)) return;
        string? selection = shownConnections == tcp && (list.SelectedItem as ListBoxItem)?.Tag is GlobePeer old ? old.Address : null;
        bool focusFirst = shownConnections != tcp || shown == null || !shown.Any(p => p.Location != null);
        shownConnections = tcp;
        shown = source.Peers; list.Items.Clear(); globe.SetPeers(shown);
        if (focusFirst && shown.FirstOrDefault(p => p.Location != null)?.Location is { } first)
            globe.FocusLongitude(first.Longitude);
        listTitle.Text = (tcp ? UiLang.T("通信先", "CONNECTED PEERS") : UiLang.T("接続元の記録", "SECURITY EVENTS")) +
            $"   /   {shown.Count} IP";
        foreach (var peer in shown)
        {
            string place = peer.Location is { } l ? l.Country + " / " + l.City + UiLang.T("（推定）", " (estimated)") : UiLang.T("地域不明・ローカルIP・未照合", "Unknown, local or not checked");
            string summary = tcp ? place + "   /   TCP " + GlobeConnections.Ports(peer)
                : place + "\n" + peer.Reasons + (UiLang.En ? $"\nLast seen {peer.LastSeen.ToLocalTime():MM/dd HH:mm:ss}" : $"\n最終記録 {peer.LastSeen.ToLocalTime():MM/dd HH:mm:ss}");
            var row = new ListBoxItem { Tag = peer, Padding = new Thickness(6, 3, 6, 3),
                Content = Retro.Col(Retro.Label($"{peer.Address}  ×{peer.Count}", tcp ? Retro.Cyan : Retro.Amber, 13),
                    Retro.Label(summary, Retro.Text, 11)) };
            list.Items.Add(row); if (peer.Address == selection) list.SelectedItem = row;
        }
        if (list.SelectedItem == null && tcp)
        {
            detail.Text = shown.Count > 0 ? UiLang.T("水色の点または一覧から通信先を選ぶと、接続数と相手ポートを表示します。",
                "Select a cyan dot or an address to view connection counts and remote ports.") :
                source.Snapshot.Available ? UiLang.T("該当するTCP接続がありません。", "No matching TCP connections.") : source.Snapshot.Status;
            return;
        }
        if (list.SelectedItem == null) detail.Text = shown.Count > 0
            ? UiLang.T("接続元を選ぶと記録の根拠を表示します。", "Select a source to see the underlying events.")
            : source.Snapshot.NeedsAccess
            ? UiLang.T("ログの読み取りには初回設定が必要です。地理データの再取得では権限は変わりません。",
                "Set up log access once. Downloading location data does not grant access.")
            : source.Snapshot.Available && !source.Snapshot.Partial
            ? UiLang.T("該当する記録がありません。", "No matching events.")
            : source.Snapshot.Status;
    }
}
