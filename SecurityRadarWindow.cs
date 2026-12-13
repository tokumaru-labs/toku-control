using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace TokuControl;

internal sealed class SecurityRadarWindow : RetroWindow
{
    readonly RadarSession session;
    readonly bool demo;
    readonly StackPanel cards = new();
    readonly UniformGrid mapGroups = new() { Columns = 2 };
    readonly ScrollViewer overview = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBlock mapHint = Retro.Label("", Retro.Text, 13);
    readonly TextBlock viewHint = Retro.Label("", Retro.Cyan, 11);
    readonly List<Button> mapButtons = new();
    readonly TextBlock status = Retro.Label(UiLang.T("NOT SCANNED / 調べる項目と説明を選べます", "NOT SCANNED / Select a check to learn more"), Retro.Cyan, 12);
    readonly TextBlock referenceStatus = Retro.Label(UiLang.T("比較基準なし / アプリ終了までのメモリ内だけで保持", "No reference / Held in memory until exit"), Retro.Dim, 11);
    readonly TextBox detail = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Retro.Background, Foreground = Retro.Text, BorderThickness = new Thickness(0), Padding = new Thickness(12), FontSize = 13 };
    internal readonly Button RefreshButton, CancelButton, ReferenceButton, MapButton, SourcesButton, HistoryButton;
    CancellationTokenSource? cancellation;
    bool closed, sourceView;
    int selected = -1;
    internal Task? Reading { get; private set; }
    internal RadarSession Session => session;
    internal string DetailText => detail.Text;
    internal int CardCount => cards.Children.Count;
    internal bool MapVisible => overview.Visibility == Visibility.Visible;
    internal IReadOnlyList<Button> MapButtons => mapButtons;
    internal int MapColumns => mapGroups.Columns;
    public SecurityRadarWindow(RadarSession session, bool demo = false) : base("security-radar", "SECURITY RADAR / ATTACK MAP", 1100, 760, true)
    {
        this.session = session; this.demo = demo;
        TextBlock.SetLineHeight(detail, 19);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = Math.Min(1100, SystemParameters.WorkArea.Width); Height = Math.Min(760, SystemParameters.WorkArea.Height);
        ShowInTaskbar = true;
        RefreshButton = Retro.Button("READ / REFRESH", UiLang.T("このPCの状態を読み取る。設定変更・昇格・送信は行いません", "Read local status without changing settings, elevating privileges or sending data"), () => Reading = RefreshAsync());
        CancelButton = Retro.Button("CANCEL", UiLang.T("進行中の読み取りを中止", "Cancel the current read"), () => cancellation?.Cancel());
        ReferenceButton = Retro.Button("SET REFERENCE", UiLang.T("取得済みの永続化4項目を比較基準に固定。安全だと承認する操作ではありません", "Set the four startup sources as a reference. This does not mark them as safe."), () => { session.SetReference(); });
        var header = Retro.Col(Retro.Label(demo ? UiLang.T("DEMO / 架空のデータ・このPCの診断ではありません", "DEMO / Sample data, no live diagnosis") : UiLang.T("LOCAL INSPECTION / 読み取り専用・手動更新", "LOCAL INSPECTION / Read only · Manual refresh"), demo ? Retro.Amber : Retro.Green, 15),
            Retro.Label(UiLang.T("保護状態 → 永続化の変化 → 認証 → 通信   |   攻撃手法との対応は調査の手がかりです", "Protection → Startup changes → Authentication → Network   /   Technique links guide your review"), Retro.Text, 12),
            Retro.Row(RefreshButton, CancelButton, ReferenceButton, QuickGuideWindow.Entry(this, QuickGuideWindow.Topic.Radar),
                Retro.Button("Autorunsc", UiLang.T("自動起動項目の任意取得・CSV比較", "Optional startup scan and CSV comparison"), () => AutorunscWindow.Open(this, demo))), status, referenceStatus);
        header.Margin = new Thickness(10, 8, 10, 6); DockPanel.SetDock(header, Dock.Top); Layout.Children.Add(header);
        var grid = new Grid { Margin = new Thickness(8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new DockPanel();
        MapButton = Retro.Button("ATTACK MAP", UiLang.T("手口と確認項目の対応図へ戻る", "Return to the map of techniques and checks"), () => SetView(false));
        SourcesButton = Retro.Button("SOURCES", UiLang.T("取得元ごとの状態・範囲を表示", "Show status and coverage for each source"), () => SetView(true));
        HistoryButton = Retro.Button(UiLang.T("検出履歴", "Detections"), UiLang.T("Defender の直近24時間の検出記録を表示", "Show Defender detections from the last 24 hours"), () => ShowSource(RadarSource.DefenderHistory));
        var tabs = Retro.Col(Retro.Row(MapButton, SourcesButton, HistoryButton), viewHint);
        DockPanel.SetDock(tabs, Dock.Top); left.Children.Add(tabs);
        left.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); grid.Children.Add(left);
        overview.Content = Retro.Col(Retro.Label(UiLang.T("ATTACK MAP / 手口と確認項目の対応図", "ATTACK MAP / Techniques and checks"), Retro.Cyan, 15), mapHint,
            Retro.Label(UiLang.T("項目をクリック → 根拠を表示。対応関係を示す図で、実際の侵入経路ではありません。", "Click an item for evidence. This map links checks to techniques and does not show an actual intrusion path."), Retro.Dim, 12), mapGroups);
        overview.SizeChanged += (_, _) => mapGroups.Columns = overview.ActualWidth < 520 ? 1 : 2;
        var content = new Grid(); content.Children.Add(detail); content.Children.Add(overview);
        var evidence = Retro.Box(UiLang.T("MAP / EVIDENCE / 対応図・根拠", "MAP / EVIDENCE"), content); Grid.SetColumn(evidence, 1); grid.Children.Add(evidence); Layout.Children.Add(grid);
        Footer.Text = UiLang.T("NO AUTO-REMEDIATION / NO UPLOAD   •   取得不可は安全判定に含めません", "NO AUTO-REMEDIATION / NO UPLOAD   •   Unavailable data remains unknown");
        session.Changed += Render;
        Closed += (_, _) => { closed = true; session.Changed -= Render; cancellation?.Cancel(); };
        Render();
    }
    internal void SetView(bool sources) { sourceView = sources; selected = sources ? 0 : -1; Render(); }
    internal void ShowSource(RadarSource source) { sourceView = true; selected = (int)source; Render(); }
    internal void SelectCard(int index) { selected = index; Render(); }
    internal async Task RefreshAsync()
    {
        if (session.Busy) return;
        cancellation?.Dispose(); cancellation = new();
        var read = session.RefreshAsync(cancellation.Token);
        await read;
        if (!closed) Render();
    }
    static Brush Color(RadarSignal signal) => signal switch { RadarSignal.Review => Retro.Amber, RadarSignal.Observed => Retro.Cyan, _ => Retro.Dim };
    RadarAssessment Assessment(RadarSource source) => session.Current.TryGetValue(source, out var read)
        ? RadarAnalysis.Assess(read, session.Reference.GetValueOrDefault(source)) : new(RadarSignal.Unknown, UiLang.T("未取得", "Not read"), UiLang.T("READ / REFRESH で読み取れます。", "Click READ / REFRESH to start."));
    RadarSignal SignalFor(RadarSource[] sources)
    {
        var states = sources.Select(Assessment).ToArray();
        return states.Any(s => s.Signal == RadarSignal.Unknown) ? RadarSignal.Unknown : states.Any(s => s.Signal == RadarSignal.Review) ? RadarSignal.Review : states.Any(s => s.Signal == RadarSignal.NotCompared) ? RadarSignal.NotCompared : RadarSignal.Observed;
    }
    void Render()
    {
        MapButton.BorderBrush = sourceView ? Retro.Border : Retro.Cyan;
        SourcesButton.BorderBrush = sourceView ? Retro.Cyan : Retro.Border;
        viewHint.Text = sourceView ? UiLang.T("表示中: SOURCES / 取得元を選択", "SOURCES / Select a source") : selected < 0 ? UiLang.T("表示中: ATTACK MAP / 全体図", "ATTACK MAP / Overview") : UiLang.T("表示中: 手口の詳細 / ATTACK MAPで全体図へ", "Technique details / ATTACK MAP for overview");
        RefreshButton.IsEnabled = !session.Busy; CancelButton.IsEnabled = session.Busy;
        ReferenceButton.IsEnabled = !session.Busy && RadarKnowledge.Persistence.All(s => session.Current.TryGetValue(s, out var r) && r.Coverage == RadarCoverage.Complete);
        var missing = session.Current.Values.Count(r => r.Coverage != RadarCoverage.Complete);
        int sourceCount = Enum.GetValues<RadarSource>().Length;
        status.Text = session.Busy ? (UiLang.En ? $"READING / {session.Current.Count} / {sourceCount} sources   ·   Up to 20 s each" : $"READING / {session.Current.Count} / {sourceCount} sources   ·   各取得は最大20秒") : session.Current.Count == 0 ? UiLang.T("NOT SCANNED / 手動で読み取りを開始", "NOT SCANNED / Start a manual read") : (UiLang.En ? $"SNAPSHOT / {session.Current.Count} sources   ·   Incomplete: {missing}   ·   Status at capture" : $"SNAPSHOT / {session.Current.Count} sources   ·   未完了 {missing}   ·   表示は取得時点の状態");
        referenceStatus.Text = session.Reference.Count == 0 ? UiLang.T("比較基準なし / 初回一覧は不審判定しません。基準はメモリ内のみ。", "No reference / First read is neutral. Reference stays in memory.") : UiLang.T("比較基準: ", "Reference: ") + session.Reference.Values.Min(r => r.CapturedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") + UiLang.T(" / 再設定まで固定・アプリ終了で破棄", " / Fixed until reset or exit");
        cards.Children.Clear();
        int count = sourceView ? sourceCount : RadarKnowledge.Techniques.Length;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            var sources = sourceView ? new[] { (RadarSource)i } : RadarKnowledge.Techniques[i].Sources;
            var signal = SignalFor(sources);
            string title = sourceView ? RadarKnowledge.Title((RadarSource)i) : RadarKnowledge.Techniques[i].Id + " / " + RadarKnowledge.Techniques[i].Title;
            var b = Retro.Button(title, UiLang.T("取得根拠と確認範囲を見る", "View evidence and coverage"), () => SelectCard(index));
            b.Content = Retro.Col(Retro.Label(title, Color(signal), 12), Retro.Label(RadarKnowledge.Signal(signal), Color(signal), 10));
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Margin = new Thickness(2, 3, 5, 3);
            if (i == selected) b.BorderBrush = Retro.Cyan;
            cards.Children.Add(b);
        }
        RenderDetails();
    }
    void RenderDetails()
    {
        bool showMap = !sourceView && selected < 0;
        overview.Visibility = showMap ? Visibility.Visible : Visibility.Collapsed;
        detail.Visibility = showMap ? Visibility.Collapsed : Visibility.Visible;
        if (showMap) { detail.Clear(); RenderMap(); return; }
        var sources = sourceView ? new[] { (RadarSource)selected } : RadarKnowledge.Techniques[selected].Sources;
        var text = new System.Text.StringBuilder();
        if (demo) text.AppendLine(UiLang.T("DEMO / 架空の例\n", "DEMO / Sample data\n"));
        if (!sourceView)
        {
            var technique = RadarKnowledge.Techniques[selected];
            text.AppendLine(technique.Id + " / " + technique.Title).AppendLine(technique.Explanation).AppendLine(UiLang.T("公式資料: ", "Official reference: ") + technique.Url).AppendLine();
            if (sources.Contains(RadarSource.Tcp) && sources.Contains(RadarSource.Udp))
                text.AppendLine(RadarAnalysis.NetworkOwnerSummary(session.Current.GetValueOrDefault(RadarSource.Tcp),
                    session.Current.GetValueOrDefault(RadarSource.Udp))).AppendLine();
        }
        foreach (var source in sources)
        {
            var assessment = Assessment(source);
            text.AppendLine("━━ " + RadarKnowledge.Title(source) + " ━━").AppendLine(RadarKnowledge.Signal(assessment.Signal)).AppendLine(assessment.Summary).AppendLine(assessment.Explanation);
            text.AppendLine(UiLang.T("次の確認", "Next steps")).AppendLine(RadarKnowledge.NextCheck(source, assessment.Signal)).AppendLine();
            if (session.Current.TryGetValue(source, out var read))
            {
                text.AppendLine(UiLang.T("取得: ", "Captured: ") + read.CapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz")).AppendLine(RadarKnowledge.Coverage(read.Coverage)).AppendLine(read.Note).AppendLine();
                if (session.Reference.TryGetValue(source, out var reference))
                    foreach (var change in RadarAnalysis.Compare(reference, read)) text.AppendLine(change.Kind + " / " + change.Name).AppendLine("  BEFORE: " + change.Before).AppendLine("  AFTER: " + change.After).AppendLine();
                if (source == RadarSource.DefenderHistory)
                {
                    text.AppendLine(UiLang.T("照合範囲: 検出時刻の前後5分。現在の一覧で同名の候補を示します。同じプロセス実体、当時の通信、検出原因を確認したものではありません。", "Scope: within five minutes before or after detection. Current name matches do not identify a specific process, its traffic at detection or the cause.")).AppendLine();
                    foreach (var row in read.Rows)
                        text.AppendLine(DefenderHistoryEvidence.Describe(row, session.Current.GetValueOrDefault(RadarSource.Tcp), session.Current.GetValueOrDefault(RadarSource.Udp)));
                }
                else
                    foreach (var row in read.Rows) text.AppendLine(row.Label).AppendLine("  " + row.Value).AppendLine();
            }
            text.AppendLine();
        }
        detail.Text = text.ToString();
        detail.ScrollToHome();
    }
    void RenderMap()
    {
        mapHint.Text = (demo ? UiLang.T("DEMO / 架空のデータ\n", "DEMO / Sample data\n") : "") + (session.Current.Count == 0
            ? UiLang.T("まだ未取得です。READ / REFRESHでこのPCの状態を読み取れます。", "No readings yet. Select READ / REFRESH to inspect this PC.")
            : UiLang.T("各項目の表示は取得できた範囲の状態です。未比較・未確認を安全判定に含めません。", "Each item reflects available data. Uncompared or unknown results do not establish safety."));
        mapGroups.Children.Clear(); mapButtons.Clear();
        (string Title, int[] Indices)[] groups = [(UiLang.T("保護状態", "Protection"), [0, 1]), (UiLang.T("永続化の変化", "Startup changes"), [2, 3, 4]), (UiLang.T("認証", "Authentication"), [5]), (UiLang.T("通信", "Network"), [6])];
        foreach (var group in groups)
        {
            var items = new StackPanel();
            foreach (int index in group.Indices)
            {
                var technique = RadarKnowledge.Techniques[index];
                var signal = SignalFor(technique.Sources);
                var button = Retro.Button(technique.Id + " / " + technique.Title, UiLang.T("この手口に対応する観測結果を開く", "Open readings linked to this technique"), () => SelectCard(index));
                button.Content = Retro.Col(Retro.Label(technique.Id + " / " + technique.Title, Color(signal), 12),
                    Retro.Label("↓ " + string.Join(" + ", technique.Sources.Select(RadarKnowledge.Title)), Retro.Text, 11),
                    Retro.Label(RadarKnowledge.Signal(signal), Color(signal), 11));
                items.Children.Add(button); mapButtons.Add(button);
            }
            mapGroups.Children.Add(Retro.Box(group.Title, items));
        }
    }
}

public sealed partial class ConsoleWindow
{
    SecurityRadarWindow? radarWindow;
    RadarSession? radarSession;
    void ShowSecurityRadar()
    {
        if (radarWindow != null) { if (radarWindow.WindowState == WindowState.Minimized) radarWindow.WindowState = WindowState.Normal; WindowPlacement.OverConsole(this, radarWindow); radarWindow.Activate(); return; }
        radarSession ??= new(preview ? new DemoRadarProbe() : new WindowsRadarProbe());
        clockRadar?.Bind(radarSession);
        radarWindow = new(radarSession, preview);
        radarWindow.Apply(settings);
        radarWindow.Closed += (_, _) => radarWindow = null;
        radarWindow.Show(); WindowPlacement.OverConsole(this, radarWindow); radarWindow.Activate();
    }
}

internal sealed class DemoRadarProbe : IRadarProbe
{
    public Task<RadarRead> ReadAsync(RadarSource source, CancellationToken cancellation)
    {
        var now = DateTimeOffset.Now;
        var rows = source switch
        {
            RadarSource.Defender => new[] { "AMServiceEnabled", "AntivirusEnabled", "RealTimeProtectionEnabled", "BehaviorMonitorEnabled", "IsTamperProtected" }.Select(k => new RadarRow(k, k, "True")).Append(new("AMRunningMode", "AMRunningMode", "Normal")).ToArray(),
            RadarSource.Firewall => new[] { "Domain", "Private", "Public" }.Select(k => new RadarRow(k, k, "True")).ToArray(),
            RadarSource.Authentication => [],
            RadarSource.DefenderHistory => [new RadarRow("1", UiLang.T("Demo.Sample（架空）", "Demo.Sample (fictional)"), @"C:\Demo\Example browser.exe", RecordedAt: now, DetectedAt: now.AddMinutes(-1))],
            RadarSource.Tcp => [new RadarRow("1", "Example browser / PID 100 / Established", "[192.0.2.10]:51000 -> [203.0.113.20]:443", new(100, "Example browser"))],
            RadarSource.Udp => [new RadarRow("1", "Example local service / PID 101", "[127.0.0.1]:5353 / UDP endpoint", new(101, "Example local service")),
                new RadarRow("2", "Example browser / PID 100", "[192.0.2.10]:51001 / UDP endpoint", new(100, "Example browser"))],
            _ => [new RadarRow("demo", "Example startup entry", "C:\\Example\\Sample.exe / illustrative only")]
        };
        return Task.FromResult(new RadarRead(source, cancellation.IsCancellationRequested ? RadarCoverage.Cancelled : RadarCoverage.Complete, now, UiLang.T("DEMO / 架空のデータ", "DEMO / Sample data"), rows));
    }
}
