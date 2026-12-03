using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TokuControl;

internal sealed class SecurityGlobe : StackPanel, IAsyncDisposable
{
    readonly Settings settings;
    readonly bool preview;
    readonly GlobeGeoStore geo;
    readonly AmbientMonitor map = new(true) { Height = 118 };
    readonly TextBlock status = Retro.Label("未取得 / 記録を読む", Retro.Dim, 10);
    readonly Button read;
    readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    CancellationTokenSource? pending;
    Task operation = Task.CompletedTask;
    bool active, closed, busy;
    GlobeWindow? window;
    GlobeRead snapshot = new([], "未取得", false);
    IReadOnlyList<GlobePeer> peers = [];
    public long Frames => map.Frames;
    internal IReadOnlyList<GlobePeer> Peers => peers;
    internal string Status => status.Text;
    internal event Action? Changed;
    internal bool AutoRefresh { get; set; }
    internal bool Busy => busy;
    internal bool HasDatabase => geo.Exists;
    internal GlobeRead Snapshot => snapshot;
    public SecurityGlobe(Settings settings, string directory, bool preview)
    {
        this.settings = settings; this.preview = preview; geo = new(directory);
        read = Retro.Button("記録を読む", "直近24時間の受信遮断・ネットワークログオン失敗を読む", () => _ = RefreshAsync());
        Children.Add(Retro.Row(read, Retro.Button("詳細 / 地域", "記録の根拠とIPの推定地域を表示", () => Open())));
        map.PeerSelected += peer => Open(peer.Address);
        Children.Add(map); Children.Add(status);
        Children.Add(Retro.Label("接続元の記録 / 攻撃者とは断定しません", Retro.Dim, 9));
        refreshTimer.Tick += (_, _) => { if (active && AutoRefresh) _ = RefreshAsync(); };
    }
    public void Step() => map.Step();
    public void SetActive(bool value)
    {
        active = value && !closed;
        if (active) refreshTimer.Start();
        else { refreshTimer.Stop(); pending?.Cancel(); window?.Close(); }
    }
    void Open(string? address = null)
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
    async Task ReadCoreAsync()
    {
        busy = true; read.IsEnabled = false;
        pending = new(); var token = pending.Token;
        status.Text = "READING / 直近24時間"; Changed?.Invoke();
        try
        {
            if (preview) { SeedDemo(); return; }
            var next = await Task.Run(() => GlobeEvidence.Read(token));
            token.ThrowIfCancellationRequested();
            IReadOnlyList<GlobePeer> located;
            try { located = await Task.Run(() => geo.Locate(next.Events), token); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or MaxMind.Db.InvalidDatabaseException)
            { located = GlobeEvidence.Group(next.Events, _ => null); next = next with { Status = next.Status + " / 地理データを読めません。再取得してください。" }; }
            token.ThrowIfCancellationRequested();
            snapshot = next; peers = located; Render();
        }
        catch (OperationCanceledException) { status.Text = "中止 / 前回の記録を保持"; }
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
            status.Text = "地理データを取得中…"; Changed?.Invoke();
            await geo.DownloadAsync(new Progress<int>(value => { if (!closed && !token.IsCancellationRequested && busy) { status.Text = $"地理データ {value}%"; Changed?.Invoke(); } }), token);
            peers = await Task.Run(() => geo.Locate(snapshot.Events), token); Render();
        }
        catch (OperationCanceledException) { status.Text = "ダウンロード中止 / 既存データを保持"; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or MaxMind.Db.InvalidDatabaseException)
        { status.Text = "地理データ取得失敗 / " + ex.GetType().Name; }
        finally { pending?.Dispose(); pending = null; busy = false; read.IsEnabled = true; Changed?.Invoke(); }
    }
    internal void Cancel() => pending?.Cancel();
    void Render()
    {
        map.SetPeers(peers);
        status.Text = snapshot.Status == "未取得" ? "未取得 / 記録を読む"
            : !snapshot.Available ? "取得不可 / 詳細で理由を確認"
            : snapshot.Partial ? $"{peers.Count} IP / 取得範囲が不完全・詳細へ"
            : peers.Count == 0 ? "該当記録なし / 安全の判定ではありません"
            : $"{peers.Count} IP / {snapshot.Events.Count} 記録 / 地域 {peers.Count(p => p.Location != null)} 件";
        if (preview) status.Text = "DEMO / 架空の記録・位置";
        Changed?.Invoke();
    }
    internal void SeedDemo()
    {
        if (!preview) return;
        var time = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.FromHours(9));
        GlobeEvent[] events = [new(1, time, "192.0.2.10", "受信接続を遮断 (5157)", "DEMO / Local port 3389"),
            new(2, time.AddMinutes(2), "198.51.100.20", "ログオン失敗 (4625)", "DEMO / Logon type 10")];
        snapshot = new(events, "DEMO / 架空の記録。実際の攻撃ではありません。", true);
        peers = [new(events[0].Address, 1, time, events[0].Reason, new(36, 138, "DEMO A", "架空の位置"), [events[0]]),
            new(events[1].Address, 1, time.AddMinutes(2), events[1].Reason, new(50, 12, "DEMO B", "架空の位置"), [events[1]])];
        map.FocusLongitude(90); Render();
    }
    public async ValueTask DisposeAsync()
    {
        if (closed) return; closed = true; refreshTimer.Stop(); pending?.Cancel(); window?.Close();
        await operation;
    }
}

internal sealed class GlobeWindow : RetroWindow
{
    readonly SecurityGlobe source;
    readonly AmbientMonitor globe = new(true) { Height = 290, MinWidth = 280 };
    readonly ListBox list = new() { Background = Retro.Background, Foreground = Retro.Text, BorderBrush = Retro.Border, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock status = Retro.Label("", Retro.Cyan, 11), detail = Retro.Label("接続元を選ぶと記録の根拠を表示します。", Retro.Text, 11);
    readonly Button read, download, cancel;
    readonly DispatcherTimer motion = new() { Interval = TimeSpan.FromMilliseconds(80) };
    IReadOnlyList<GlobePeer>? shown;
    public GlobeWindow(SecurityGlobe source, Settings settings) : base("globe", "GLOBE / INBOUND EVIDENCE", 980, 720, true)
    {
        this.source = source;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(980, SystemParameters.WorkArea.Width); Height = Math.Min(720, SystemParameters.WorkArea.Height);
        read = Retro.Button("記録を読む", "Securityログの4625と5157を読み取る", () => _ = source.RefreshAsync());
        download = Retro.Button("地理データを取得", "DB-IPの公開地理データをダウンロード。接続元IPは送信しません", () =>
        {
            if (MessageBox.Show(this, "DB-IPの地理データをダウンロードします。\n通信量は約60MB、保存先では約120MB使います。\n取得後はPC内で照合し、接続元IPは外部に送信しません。\n\nDB-IP / CC BY 4.0。取得しますか？", "地理データ", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                _ = source.DownloadAsync();
        });
        cancel = Retro.Button("中止", "現在の読み取り・ダウンロードを中止", source.Cancel);
        var auto = new CheckBox { Content = "30秒ごとに読む", Foreground = Retro.Text, Margin = new Thickness(8), IsChecked = source.AutoRefresh };
        auto.Click += (_, _) => { source.AutoRefresh = auto.IsChecked == true; if (source.AutoRefresh) _ = source.RefreshAsync(); };
        var header = Retro.Col(Retro.Label("接続元の記録 / 攻撃者の身元を特定する表示ではありません", Retro.Amber, 13),
            Retro.Row(read, download, cancel, auto), status,
            Retro.Label("黄: 受信接続の遮断 / 赤: ネットワークログオン失敗。通常の通信先やログオン成功は表示しません。", Retro.Dim, 11));
        header.Margin = new Thickness(10); DockPanel.SetDock(header, Dock.Top); Layout.Children.Add(header);
        var foot = Retro.Col(Retro.Label("地域はIPからの推定で、本人の住所ではありません。VPN・中継・偽装の影響があります。\n記録がない場合も、監査が無効・ログ保存範囲外・ルーターで遮断された可能性があります。監査設定は変更しません。", Retro.Dim, 11),
            Retro.Button("IP Geolocation by DB-IP / CC BY 4.0", "地理データの提供元をブラウザーで開く", () =>
            {
                try { using var p = Process.Start(new ProcessStartInfo("https://db-ip.com/db/download/ip-to-city-lite") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { Footer.Text = "ブラウザーを開けませんでした"; }
            }));
        foot.Margin = new Thickness(10); DockPanel.SetDock(foot, Dock.Bottom); Layout.Children.Add(foot);
        var columns = new Grid { Margin = new Thickness(10, 0, 10, 0) };
        columns.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); columns.ColumnDefinitions.Add(new() { Width = new GridLength(1.15, GridUnitType.Star) });
        var left = new DockPanel(); DockPanel.SetDock(globe, Dock.Top); left.Children.Add(globe);
        left.Children.Add(new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); columns.Children.Add(left);
        Grid.SetColumn(list, 1); columns.Children.Add(list); Layout.Children.Add(columns);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: GlobePeer peer }) return;
            if (peer.Location is { } location) globe.FocusLongitude(location.Longitude);
            detail.Text = peer.Address + "\n" + (peer.Location is { } l ? l.Country + " / " + l.City + "（推定）" : "地域不明・ローカルIP・未照合") + "\n" +
                string.Join("\n", peer.Events.Take(4).Select(e => $"{e.Time.ToLocalTime():MM/dd HH:mm:ss} / ID {e.RecordId}\n{e.Reason}\n{e.Detail}"));
        };
        globe.PeerSelected += peer => SelectPeer(peer.Address);
        source.Changed += Render;
        motion.Tick += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized && list.SelectedItem == null) globe.Step(); };
        Loaded += (_, _) => motion.Start();
        Closed += (_, _) => { motion.Stop(); source.Changed -= Render; source.Cancel(); };
        Apply(settings); Render();
    }
    internal void SelectPeer(string address)
    {
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(item => item.Tag is GlobePeer peer && peer.Address == address);
        if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
    }
    void Render()
    {
        status.Text = source.Status + "\n" + source.Snapshot.Status + (source.HasDatabase ? " / 地理データあり" : " / 地理データ未取得");
        read.IsEnabled = download.IsEnabled = !source.Busy; cancel.IsEnabled = source.Busy;
        if (ReferenceEquals(shown, source.Peers)) return;
        string? selection = (list.SelectedItem as ListBoxItem)?.Tag is GlobePeer old ? old.Address : null;
        shown = source.Peers; list.Items.Clear(); globe.SetPeers(shown);
        foreach (var peer in shown)
        {
            string place = peer.Location is { } l ? l.Country + " / " + l.City + "（推定）" : "地域不明・ローカルIP・未照合";
            var row = new ListBoxItem { Tag = peer, Content = Retro.Col(Retro.Label($"{peer.Address}  ×{peer.Count}", Retro.Amber, 13),
                Retro.Label(place + "\n" + peer.Reasons + $"\n最終記録 {peer.LastSeen.ToLocalTime():MM/dd HH:mm:ss}", Retro.Text, 10)) };
            list.Items.Add(row); if (peer.Address == selection) list.SelectedItem = row;
        }
        if (shown.Count == 0) detail.Text = "表示できる接続元の記録はありません。\n\n" + source.Snapshot.Status;
        Footer.Text = "WINDOWS SECURITY LOG / 直近24時間・最大1000記録 / IP照合はオフライン";
    }
}
