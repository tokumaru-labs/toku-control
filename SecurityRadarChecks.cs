using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TokuControl;

internal static class SecurityRadarChecks
{
    internal sealed class Probe : IRadarProbe
    {
        public Func<RadarSource, CancellationToken, Task<RadarRead>> Read = (s, _) => Task.FromResult(Complete(s));
        public int Calls;
        public Task<RadarRead> ReadAsync(RadarSource source, CancellationToken cancellation) { Calls++; cancellation.ThrowIfCancellationRequested(); return Read(source, cancellation); }
    }
    static RadarRead Complete(RadarSource source, params RadarRow[] rows) => new(source, RadarCoverage.Complete, DateTimeOffset.Now, "fixture", rows);
    public static async Task<Dictionary<string, bool>> Run()
    {
        var result = new Dictionary<string, bool>();
        var before = Complete(RadarSource.RunKeys, new("a", "Alpha", "old"), new("b", "Beta", "same"), new("c", "Removed", "old"));
        var after = Complete(RadarSource.RunKeys, new("a", "Alpha", "new"), new("b", "Beta", "same"), new("d", "Added", "new"));
        var changes = RadarAnalysis.Compare(before, after);
        result["radar explicit add change remove"] = changes.Length == 3 && changes.Single(c => c.Kind == "CHANGED").Before == "old" && changes.Any(c => c.Kind == "ADDED") && changes.Any(c => c.Kind == "REMOVED");
        result["radar first inventory is not suspicious"] = RadarAnalysis.Assess(before).Signal == RadarSignal.NotCompared;
        result["radar unchanged is observation not assurance"] = RadarAnalysis.Assess(before, before).Signal == RadarSignal.Observed;
        var firstInventory = RadarKnowledge.NextCheck(before.Source, RadarAnalysis.Assess(before).Signal);
        result["radar first Run inventory guides both reference and value inspection"] =
            firstInventory.Contains("SET REFERENCE") && firstInventory.Contains("値名") && firstInventory.Contains("引数");
        var task = Complete(RadarSource.ScheduledTasks, new RadarRow("task", "Example task", "old"));
        var partialTask = task with { Coverage = RadarCoverage.Partial, Rows = [] };
        var partialGuide = RadarKnowledge.NextCheck(task.Source, RadarAnalysis.Assess(partialTask, task).Signal);
        result["radar partial task guides visible actions without implying a comparison"] =
            partialGuide.Contains("未確認") && partialGuide.Contains("タスク スケジューラ") &&
            !partialGuide.Contains("SET REFERENCE") && !partialGuide.Contains("BEFORE / AFTER");
        foreach (var coverage in new[] { RadarCoverage.Partial, RadarCoverage.Unavailable, RadarCoverage.Cancelled })
        {
            var failed = after with { Coverage = coverage, Rows = [] };
            result["radar " + coverage + " never infers deletion"] = RadarAnalysis.Compare(before, failed).Length == 0 && RadarAnalysis.Compare(failed, before).Length == 0 && RadarAnalysis.Assess(failed, before).Signal == RadarSignal.Unknown;
        }
        result["radar compares values exactly but keys case insensitive"] = RadarAnalysis.Compare(Complete(RadarSource.RunKeys, new RadarRow("A", "X", "value")), Complete(RadarSource.RunKeys, new RadarRow("a", "X", "Value"))).Single().Kind == "CHANGED";
        result["radar cross-source comparisons rejected"] = RadarAnalysis.Compare(before, after with { Source = RadarSource.Services }).Length == 0;
        var demo = new DemoRadarProbe();
        var defender = await demo.ReadAsync(RadarSource.Defender, default);
        result["radar enabled defender observation"] = RadarAnalysis.Assess(defender).Signal == RadarSignal.Observed;
        result["radar absent defender field unknown"] = RadarAnalysis.Assess(defender with { Rows = defender.Rows.Where(r => r.Key != "IsTamperProtected").ToArray() }).Signal == RadarSignal.Unknown;
        result["radar disabled defender review"] = RadarAnalysis.Assess(defender with { Rows = defender.Rows.Select(r => r.Key == "AntivirusEnabled" ? r with { Value = "False" } : r).ToArray() }).Signal == RadarSignal.Review;
        result["radar malformed defender not enabled"] = RadarAnalysis.Assess(defender with { Rows = defender.Rows.Select(r => r.Key == "IsTamperProtected" ? r with { Value = "Unknown" } : r).ToArray() }).Signal == RadarSignal.Unknown;
        result["radar absent firewall profile unknown"] = RadarAnalysis.Assess(Complete(RadarSource.Firewall, new RadarRow("Public", "Public", "True"))).Signal == RadarSignal.Unknown;
        result["radar disabled firewall review"] = RadarAnalysis.Assess(Complete(RadarSource.Firewall, new RadarRow("Public", "Public", "False"))).Signal == RadarSignal.Review;
        result["radar zero auth events observational"] = RadarAnalysis.Assess(Complete(RadarSource.Authentication)).Signal == RadarSignal.Observed;
        result["radar logon failure review not compromise"] = RadarAnalysis.Assess(Complete(RadarSource.Authentication, new RadarRow("1", "4625 / logon type 3", "fixture"))).Signal == RadarSignal.Review;
        var cleared = RadarAnalysis.Assess(Complete(RadarSource.Authentication, new RadarRow("1", "1102 / logon type n/a", "fixture")));
        result["radar cleared log review gives the actual reason"] = cleared.Signal == RadarSignal.Review &&
            cleared.Summary.Contains("ログオン失敗 0 件 / 監査ログ消去 1 件") &&
            RadarKnowledge.NextCheck(RadarSource.Authentication, cleared.Signal).Contains("1102");
        result["radar remote connection never automatically malicious"] = RadarAnalysis.Assess(await demo.ReadAsync(RadarSource.Tcp, default)).Signal == RadarSignal.Observed;
        static RadarRow Endpoint(string key, int pid, string? name) => new(key, "display label", "endpoint", new(pid, name));
        var tcp = Complete(RadarSource.Tcp, Endpoint("1", 42, "Browser"), Endpoint("2", 42, "Browser"), Endpoint("3", 51, "Browser"));
        var udp = Complete(RadarSource.Udp, Endpoint("1", 42, "browser"), Endpoint("2", 51, "Other"), Endpoint("3", 53, "Browser"));
        var overlap = RadarAnalysis.NetworkOwnerSummary(tcp, udp);
        result["radar network groups by both PID and name and counts rows"] =
            overlap.Contains("PID 42 / Browser　TCP 2 行・UDP 1 行") && !overlap.Contains("PID 53 /");
        result["radar network excludes conflicting owners"] = !overlap.Contains("PID 51 /") && overlap.Contains("名前が異なるため除外: 1 件");
        var ambiguousTcp = tcp with { Rows = [.. tcp.Rows, Endpoint("4", 42, null)] };
        result["radar unidentified owner prevents attribution for its PID"] =
            !RadarAnalysis.NetworkOwnerSummary(ambiguousTcp, udp).Contains("PID 42 /");
        result["radar incomplete network observations defer matching"] =
            Enum.GetValues<RadarCoverage>().Where(c => c != RadarCoverage.Complete).All(c =>
                RadarAnalysis.NetworkOwnerSummary(tcp with { Coverage = c }, udp).Contains("照合保留") &&
                !RadarAnalysis.NetworkOwnerSummary(tcp, udp with { Coverage = c }).Contains("PID 42 /")) &&
            RadarAnalysis.NetworkOwnerSummary(tcp, null).Contains("UDP: 未取得");
        var legacy = Complete(RadarSource.Udp, new RadarRow("1", "Browser / PID 42", "local"));
        result["radar never matches by display label alone"] = !RadarAnalysis.NetworkOwnerSummary(tcp, legacy).Contains("PID 42 /");
        var crowded = Enumerable.Range(1, 21).Select(pid => Endpoint(pid.ToString(), pid, "fixture")).ToArray();
        var limited = RadarAnalysis.NetworkOwnerSummary(tcp with { Rows = crowded }, udp with { Rows = crowded });
        result["radar network summary caps display and reports the full match count"] =
            limited.Contains("PID 20 / fixture") && !limited.Contains("PID 21 / fixture") && limited.Contains("一致 21 件のうち先頭 20 件");
        const string ownerJson = """{"State":"Complete","CapturedAt":"2026-11-11T00:00:00Z","Note":"fixture","Rows":[{"Key":"1","Label":"display","Value":"local","Owner":{"Pid":42,"Name":"Browser"}}]}""";
        result["radar reads structured process ownership from probe JSON"] =
            WindowsRadarProbe.Parse(RadarSource.Tcp, ownerJson).Rows.Single().Owner == new RadarOwner(42, "Browser");
        const string detectionJson = """{"State":"Partial","CapturedAt":"2026-11-11T01:01:00Z","Note":"fixture","Rows":[{"Key":"1","Label":"Fixture.Detection","Value":"C:\\Fixture\\Browser.exe","RecordedAt":"2026-11-11T01:00:50Z","DetectedAt":"2026-11-11T01:00:00Z"}]}""";
        var history = WindowsRadarProbe.Parse(RadarSource.DefenderHistory, detectionJson);
        var detection = history.Rows.Single();
        var detected = detection.DetectedAt!.Value;
        var nearby = tcp with { CapturedAt = detected.AddMinutes(5) };
        var old = udp with { CapturedAt = detected.AddMinutes(-5).AddTicks(-1) };
        var evidence = DefenderHistoryEvidence.Describe(detection, nearby, old);
        result["radar detection keeps both times and matches only within five minutes per network source"] =
            detection.RecordedAt - detected == TimeSpan.FromSeconds(50) && evidence.Contains("PID 42 (2 行)") &&
            evidence.Contains("PID 51 (1 行)") && !evidence.Contains("PID 53") && evidence.Contains("5分を超える");
        result["radar detection defers missing times, names or incomplete sources"] =
            !DefenderHistoryEvidence.Describe(detection with { DetectedAt = null }, nearby, null).Contains("同名候補") &&
            !DefenderHistoryEvidence.Describe(detection, nearby with { Coverage = RadarCoverage.Partial }, null).Contains("同名候補") &&
            new[] { "", "Unknown", @"C:\Unknown.exe", "cmd.exe /c Browser.exe", @"cmd /c C:\Tools\Browser.exe",
                @"powershell -File C:\Tools\Browser.exe", @"C:\Windows\System32\cmd /c .\Browser.exe",
                @"C:\Windows\System32\powershell -File .\Browser.exe", @"C:\Tools\..\Browser.exe", @"relative\Browser.exe", "Browser" }.All(name =>
                !DefenderHistoryEvidence.Describe(detection with { Value = name }, nearby, null).Contains("同名候補"));
        var demoTcp = Complete(RadarSource.Tcp, Endpoint("1", 100, "Example browser")) with { CapturedAt = detected.AddMinutes(-5) };
        result["radar explicitly handles simple names and absolute paths with spaces at the negative time boundary"] =
            new[] { "Example browser.exe", @"C:\Program Files\Example browser.EXE", @"""C:\Program Files\Example browser.exe""" }.All(value =>
                DefenderHistoryEvidence.Describe(detection with { Value = value }, demoTcp, null).Contains("PID 100 (1 行)"));
        result["radar detection excludes conflicting and unidentified rows for the same PID"] =
            new string?[] { "Other", null }.All(name =>
                !DefenderHistoryEvidence.Describe(detection, nearby with { Rows = [.. nearby.Rows, Endpoint("4", 42, name)] }, null).Contains("PID 42 ("));
        result["radar detection fields cannot forge another evidence line"] =
            !DefenderHistoryEvidence.Describe(detection with { Label = "Fixture\nspoofed", Value = "Browser.exe\r" }, nearby, null)
                .Contains("\nspoofed") && !DefenderHistoryEvidence.Describe(detection with { Value = "Browser.exe\r" }, nearby, null).Contains("PID 42 (");
        var unknownOwners = nearby with { Rows = [Endpoint("1", 0, "Browser"), Endpoint("2", 12, null), Endpoint("3", -1, "Browser")] };
        result["radar detection excludes unresolved and nonpositive PIDs"] =
            !DefenderHistoryEvidence.Describe(detection, unknownOwners, null).Contains("PID 12 (") &&
            DefenderHistoryEvidence.Describe(detection, unknownOwners, null).Contains("同名候補なし");
        result["radar partial detections remain visible independently of protection and technique assessments"] =
            RadarAnalysis.Assess(history).Signal == RadarSignal.Review && RadarAnalysis.Assess(history).Summary.Contains("一部のみ") &&
            RadarAnalysis.Assess(history with { Rows = [] }).Signal == RadarSignal.Unknown &&
            RadarAnalysis.Assess(Complete(RadarSource.DefenderHistory)).Signal == RadarSignal.Observed &&
            !RadarKnowledge.Techniques.Any(t => t.Sources.Contains(history.Source)) && !RadarKnowledge.Persistence.Contains(history.Source);
        var probe = new Probe(); var session = new RadarSession(probe);
        result["radar no baseline before reading"] = !session.SetReference() && probe.Calls == 0;
        await session.RefreshAsync(default);
        result["radar reads all sources without auto baseline"] = probe.Calls == 10 && session.Reference.Count == 0;
        result["radar manual baseline"] = session.SetReference() && session.Reference.Count == 4;
        var reference = session.Reference[RadarSource.RunKeys];
        probe.Read = (s, _) => throw new UnauthorizedAccessException();
        await session.RefreshAsync(default);
        result["radar failed refresh replaces stale current and keeps baseline"] = session.Current.Values.All(r => r.Coverage == RadarCoverage.Unavailable) && ReferenceEquals(reference, session.Reference[RadarSource.RunKeys]) && !session.SetReference();
        var gate = new TaskCompletionSource();
        probe.Read = async (s, token) => { await gate.Task.WaitAsync(token); return Complete(s); };
        var pending = session.RefreshAsync(default);
        var calls = probe.Calls; await session.RefreshAsync(default);
        result["radar concurrent refresh and baseline blocked"] = probe.Calls == calls && !session.SetReference();
        gate.SetResult(); await pending;
        using var cancel = new CancellationTokenSource(); cancel.Cancel(); await session.RefreshAsync(cancel.Token);
        result["radar cancellation finishes all sources honestly"] = !session.Busy && session.Current.Count == 10 && session.Current.Values.All(r => r.Coverage == RadarCoverage.Cancelled);
        var json = "{\"State\":\"Complete\",\"CapturedAt\":\"2026-11-01T00:00:00Z\",\"Note\":\"fixture\",\"Rows\":[{\"Key\":\"a\",\"Label\":\"日本語\",\"Value\":\"$(do not execute)\"}]}";
        result["radar unicode and command-looking strings remain data"] = WindowsRadarProbe.Parse(RadarSource.RunKeys, json).Rows.Single().Value == "$(do not execute)";
        bool Throws(string value) { try { WindowsRadarProbe.Parse(RadarSource.RunKeys, value); return false; } catch { return true; } }
        result["radar malformed coverage rejected"] = Throws(json.Replace("Complete", "Safe")) && Throws(json.Replace("Complete", "999"));
        result["radar duplicate keys rejected"] = Throws(json.Replace("}]", "},{\"Key\":\"A\",\"Label\":\"duplicate\",\"Value\":\"x\"}]"));
        result["radar invalid JSON rejected"] = Throws("{broken");
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("12345")); using var reader = new StreamReader(stream);
        try { await WindowsRadarProbe.BoundedReadAsync(reader, 4, default); result["radar output memory bound"] = false; } catch (InvalidDataException) { result["radar output memory bound"] = true; }
        var info = WindowsRadarProbe.StartInfo(RadarSource.Tcp);
        result["radar trusted fixed probe without elevation or policy bypass"] = Path.IsPathFullyQualified(info.FileName) && !info.UseShellExecute && info.CreateNoWindow && info.Verb != "runas" && info.ArgumentList.Contains("-NoProfile") && !info.ArgumentList.Contains("-ExecutionPolicy") && !info.Environment["PSModulePath"]!.Contains("Users", StringComparison.OrdinalIgnoreCase);
        result["radar all fixed probes fit Windows command line on CRLF checkouts"] = Enum.GetValues<RadarSource>().All(source =>
            WindowsRadarProbe.StartInfo(source).ArgumentList.Last().ReplaceLineEndings("\r\n").Length <= 15000);
        foreach (var check in await AutorunscChecks.Run()) result[check.Key] = check.Value;
        return result;
    }
    public static int RunCli(string[] args, bool live)
    {
        var index = Array.IndexOf(args, "--result");
        if (index < 0 || index + 1 >= args.Length) return 2;
        var checks = Run().GetAwaiter().GetResult();
        foreach (var test in RoutingChecks.Run().GetAwaiter().GetResult()) checks[test.Key] = test.Value;
        foreach (var test in LauncherChecks.Run()) checks[test.Key] = test.Value;
        foreach (var test in UpdaterChecks.Run().GetAwaiter().GetResult()) checks[test.Key] = test.Value;
        var report = new Dictionary<string, object>(checks.ToDictionary(p => p.Key, p => (object)p.Value));
        if (live)
        {
            var session = new RadarSession(new WindowsRadarProbe()); session.RefreshAsync(default).GetAwaiter().GetResult();
            // Test evidence contains only status/count metadata, never accounts, IPs or commands.
            report["sources"] = session.Current.Values.Select(r => new { source = r.Source.ToString(), coverage = r.Coverage.ToString(), count = r.Rows.Length, r.CapturedAt, r.Note }).ToArray();
            report["live collection completed"] = session.Current.Count == 10;
        }
        report["passed"] = checks.Values.All(v => v);
        var path = Path.GetFullPath(args[index + 1]); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return checks.Values.All(v => v) ? 0 : 1;
    }
}

public sealed partial class ConsoleWindow
{
    public async Task CaptureRadarChecks(string directory)
    {
        Directory.CreateDirectory(directory); var checks = new Dictionary<string, object>();
        try
        {
            var aboutButton = Descendants<Button>(Layout).Single(b => Equals(b.Content, "このアプリについて"));
            aboutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var about = OwnedWindows.OfType<AboutWindow>().Single();
            about.UpdateLayout();
            var aboutLabels = Descendants<TextBlock>(about).ToArray();
            var officialLink = aboutLabels.SelectMany(t => t.Inlines.OfType<System.Windows.Documents.Hyperlink>()).Single();
            checks["about credits the developer and preserves the license"] = about.IsVisible &&
                aboutLabels.Any(t => t.Text.Contains("開発元　Tokumaru Labs")) && aboutLabels.Any(t => t.Text.Contains("GPL-3.0-only"));
            checks["about shows the official HTTPS destination without launching from preview"] =
                officialLink.NavigateUri.AbsoluteUri == "https://tokumaru-labs.github.io/" && !officialLink.IsEnabled;
            aboutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["about reuses its window"] = OwnedWindows.OfType<AboutWindow>().Single() == about;
            Capture(about, Path.Combine(directory, "about.png"));
            Descendants<Button>(about).Single(b => Equals(b.Content, "閉じる")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["closing about returns to the console"] = IsVisible && !about.IsVisible;

            Button GuideButton(RetroWindow host) => Descendants<Button>(host.Layout).Single(b => Equals(b.Content, "使い方"));
            GuideButton(this).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var mainGuide = OwnedWindows.OfType<QuickGuideWindow>().Single();
            var tabs = Descendants<TabControl>(mainGuide).Single();
            checks["console guide opens without starting radar or intel"] = mainGuide.IsVisible && radarSession == null && intelWindow == null &&
                tabs.SelectedItem is TabItem { Header: "ホーム" } &&
                Descendants<TextBlock>(mainGuide).Any(t => t.Text.Contains("並べ替え"));
            tabs.SelectedIndex = (int)QuickGuideWindow.Topic.Radar; mainGuide.UpdateLayout();
            checks["PC guide remains reachable from home"] = tabs.SelectedItem is TabItem { Header: "PCを点検" };
            tabs.SelectedIndex = (int)QuickGuideWindow.Topic.Changes; mainGuide.UpdateLayout();
            checks["comparison guide explains the manual reference"] = Descendants<TextBlock>(mainGuide).Any(t => t.Text.Contains("SET REFERENCE"));
            GuideButton(this).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["same launcher reuses its guide"] = OwnedWindows.OfType<QuickGuideWindow>().Single() == mainGuide && tabs.SelectedIndex == (int)QuickGuideWindow.Topic.Home;
            mainGuide.UpdateLayout();
            Capture(mainGuide, Path.Combine(directory, "quick-guide.png"));
            mainGuide.Width = mainGuide.MinWidth; mainGuide.Height = mainGuide.MinHeight; mainGuide.UpdateLayout();
            var steps = Descendants<ScrollViewer>(tabs).Single(s => s.Content is StackPanel);
            checks["small guide scrolls to the last step"] = steps.ScrollableHeight > 0 &&
                steps.ExtentWidth <= steps.ViewportWidth + 1;
            steps.ScrollToBottom(); mainGuide.UpdateLayout();
            checks["last step reachable"] = steps.VerticalOffset >= steps.ScrollableHeight - 1;
            Descendants<Button>(mainGuide).Single(b => Equals(b.Content, "閉じる")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SelectSection("security"); var first = radarWindow!; SelectSection("security");
            first.SourcesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var autorunscButton = Descendants<Button>(first.Layout).Single(b => Equals(b.Content, "Autorunsc"));
            autorunscButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var optional = first.OwnedWindows.OfType<AutorunscWindow>().Single();
            checks["autorunsc opens without collecting in preview"] = optional.IsVisible && !optional.CanCollect && optional.DisplayedRows == 0 && first.Session.Current.Count == 0;
            optional.Close();
            var importWindow = new AutorunscWindow(false) { Owner = first };
            importWindow.Show();
            var fixture = Path.Combine(directory, "autorunsc-fixture.csv");
            await File.WriteAllTextAsync(fixture, AutorunscChecks.Header + AutorunscChecks.First);
            await importWindow.ReadFile(Path.GetFullPath(fixture), false);
            bool initialRows = importWindow.DisplayedRows == 1;
            importWindow.SetReference();
            await File.WriteAllTextAsync(fixture, AutorunscChecks.Header + AutorunscChecks.First.Replace("sample.exe", "updated.exe"));
            await importWindow.ReadFile(Path.GetFullPath(fixture), false);
            checks["autorunsc imported CSV baseline and changed rows"] = initialRows && importWindow.DisplayedRows == 2 && importWindow.StatusText.Contains("差分 1 件");
            await File.WriteAllTextAsync(fixture, "incomplete");
            await importWindow.ReadFile(Path.GetFullPath(fixture), false);
            checks["autorunsc failed read keeps last result"] = importWindow.StatusText.Contains("取得失敗") && importWindow.DisplayedRows == 2;
            importWindow.Close(); File.Delete(fixture);
            var priorDetail = first.DetailText;
            GuideButton(first).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var radarGuide = first.OwnedWindows.OfType<QuickGuideWindow>().Single();
            checks["Radar enters PC guide directly"] = Descendants<TabControl>(radarGuide).Single().SelectedItem is TabItem { Header: "PCを点検" };
            radarGuide.Close();
            checks["radar guide preserves evidence without reading or setting a reference"] = !mainGuide.IsVisible && !radarGuide.IsVisible &&
                first.DetailText == priorDetail && !first.MapVisible && first.Session.Current.Count == 0 && first.Session.Reference.Count == 0;
            SetHomeVisible("clock", true); clockTheme.SelectedIndex = 1;
            checks["clock displays unmeasured radar without collecting"] = clockRadar!.Buttons.All(b => b.Content.ToString()!.Contains("未取得")) && radarSession!.Current.Count == 0;
            clockRadar.Buttons[3].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["clock opens TCP evidence without scanning"] = first.DetailText.Contains("TCP connections") && first.DetailText.Contains("次の確認") && radarSession!.Current.Count == 0;
            first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["singleton"] = ReferenceEquals(first, radarWindow);
            checks["no scan on opening"] = radarSession!.Current.Count == 0;
            checks["radar visible and contained"] = first.IsVisible && first.ShowInTaskbar && WindowPlacement.WorkArea(first).Contains(WindowPlacement.NativeBounds(first));
            checks["opens explicit map before collection"] = first.MapVisible && first.MapButtons.Count == 7;
            first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["map navigation does not collect"] = first.MapVisible && first.Session.Current.Count == 0;
            await first.RefreshAsync(); first.UpdateLayout();
            checks["ten demo sources"] = first.Session.Current.Count == 10 && first.CardCount == 7;
            checks["refresh keeps map visible"] = first.MapVisible && first.MapButtons.Count == 7;
            first.HistoryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["detection history opens separate demo evidence and same-name candidates"] =
                first.CardCount == 10 && first.DetailText.Contains("Demo.Sample") && first.DetailText.Contains("記録時刻:") &&
                first.DetailText.Contains("検出時刻:") && first.DetailText.Contains("PID 100 (1 行)") && first.DetailText.Contains("当時の通信");
            first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["reference pending on clock"] = clockRadar!.Buttons[1].Content.ToString()!.Contains("未比較");
            checks["baseline button works"] = first.ReferenceButton.IsEnabled;
            first.ReferenceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["reference notifies clock"] = clockRadar!.Buttons[1].Content.ToString()!.Contains("観測済");
            clockRadar.Buttons[3].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["network guidance opens actual sampled peer"] = first.DetailText.Contains("203.0.113.20") && first.DetailText.Contains("PID") && first.DetailText.Contains("次の確認");
            Capture(panels["clock"], Path.Combine(directory, "clock-radar-demo.png"));
            first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["explicit reference set"] = first.Session.Reference.Count == 4;
            first.MapButtons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["map opens evidence"] = first.DetailText.Contains("T1547.001") && first.DetailText.Contains("DEMO");
            checks["autorun map shows separate registry and shortcut checks"] =
                first.DetailText.Contains("値名") && first.DetailText.Contains("ショートカット自体");
            Capture(first, Path.Combine(directory, "radar-detail.png"));
            var mixed = new RadarSession(new SecurityRadarChecks.Probe { Read = (source, _) => Task.FromResult(
                source == RadarSource.Defender ? new RadarRead(source, RadarCoverage.Complete, DateTimeOffset.Now, "fixture", [new("RealTimeProtectionEnabled", "RealTimeProtectionEnabled", "False")]) :
                new RadarRead(source, RadarCoverage.Unavailable, DateTimeOffset.Now, "fixture: access denied", [])) });
            RadarSource opened = RadarSource.Udp;
            var monitor = new RadarSnapshotPanel(false, source => opened = source); monitor.Bind(mixed);
            await mixed.RefreshAsync(default); monitor.Buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["partial group preserves known warning and unknown sibling"] = monitor.Buttons[0].Content.ToString()!.Contains("要確認+未確認") &&
                monitor.Buttons[2].Content.ToString()!.Contains("未確認") && opened == RadarSource.Defender;
            monitor.Bind(null);
            bool allNodes = true;
            for (int i = 0; i < RadarKnowledge.Techniques.Length; i++)
            {
                first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                first.MapButtons[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                allNodes &= !first.MapVisible && first.DetailText.Contains(RadarKnowledge.Techniques[i].Id);
            }
            checks["all map nodes open their evidence"] = allNodes;
            first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            int networkIndex = Array.FindIndex(RadarKnowledge.Techniques, t => t.Id == "T1071");
            first.MapButtons[networkIndex].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["network map connects both demo lists and retains the raw evidence"] = first.DetailText.Contains("TCP・UDP の所有プロセス照合") &&
                first.DetailText.Contains("PID 100 / Example browser　TCP 1 行・UDP 1 行") &&
                first.DetailText.Contains("203.0.113.20") && first.DetailText.Contains("[127.0.0.1]:5353");
            first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); first.UpdateLayout();
            checks["attack map button returns to overview"] = first.MapVisible && first.MapButtons.Count == 7 && first.DetailText.Length == 0;
            Capture(first, Path.Combine(directory, "radar-map.png"));
            first.SourcesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); first.SelectCard(7);
            checks["source details"] = first.CardCount == 10 && first.DetailText.Contains("203.0.113.20") && first.DetailText.Contains("OBSERVED");
            first.MapButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["source to map retains observations and reference"] = first.MapVisible && first.Session.Current.Count == 10 && first.Session.Reference.Count == 4;
            first.Width = 760; first.Height = 540; first.UpdateLayout();
            var historyBounds = first.HistoryButton.TransformToAncestor(first).TransformBounds(new Rect(first.HistoryButton.RenderSize));
            var mapLeft = first.MapButton.TranslatePoint(new Point(), first).X;
            checks["detection tab fits radar navigation at small width"] = first.HistoryButton.IsVisible &&
                historyBounds.Width > 0 && historyBounds.Right <= mapLeft + 340 && historyBounds.Right <= first.ActualWidth;
            checks["toolbar fits small window"] = first.ReferenceButton.TranslatePoint(new Point(first.ReferenceButton.ActualWidth, 0), first).X < first.ActualWidth;
            checks["small map uses one column within window"] = first.MapColumns == 1 && first.MapButtons.All(b => b.TranslatePoint(new Point(b.ActualWidth, 0), first).X <= first.ActualWidth);
            Capture(first, Path.Combine(directory, "radar-small.png"));
            first.Close(); SelectSection("security");
            checks["reopen preserves session reference"] = radarWindow != null && !ReferenceEquals(first, radarWindow) && radarWindow.Session.Reference.Count == 4;
            radarWindow!.Close();
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var delayed = new SecurityRadarChecks.Probe { Read = async (s, _) => { await gate.Task; return new RadarRead(s, RadarCoverage.Complete, DateTimeOffset.Now, "delayed fixture", []); } };
            radarSession = new(delayed); ShowSecurityRadar();
            var closing = radarWindow!; var pending = closing.RefreshAsync();
            closing.Close(); ShowSecurityRadar(); var reopened = radarWindow!;
            checks["reopened window waits for active read"] = !reopened.RefreshButton.IsEnabled;
            gate.SetResult(); await pending;
            checks["reopened window observes completion"] = reopened.RefreshButton.IsEnabled && !reopened.CancelButton.IsEnabled && reopened.Session.Current.Count == 10;
            reopened.Close();
        }
        catch (Exception ex) { checks["error"] = ex.ToString(); }
        checks["passed"] = checks.Count >= 9 && checks.Values.All(v => v is true);
        File.WriteAllText(Path.Combine(directory, "radar-ui-checks.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(checks["passed"] is true ? 0 : 1);
    }
}
