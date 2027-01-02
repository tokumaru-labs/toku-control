using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VirtualTerminal;
using VirtualTerminal.Model;

namespace TokuControl;

internal static class MonitorChecks
{
    public static int Run(string[] args)
    {
        int index = Array.IndexOf(args, "--result");
        if (index < 0 || index + 1 >= args.Length) return 2;
        var checks = new Dictionary<string, object>();
        try
        {
            var network = new NetworkRates();
            checks["network begins with baseline"] = !network.Update([new("a", 900, 500)], 10).Ready;
            var rate = network.Update([new("a", 2900, 900)], 12);
            checks["network rates use elapsed seconds"] = rate.Received == 1000 && rate.Sent == 200;
            rate = network.Update([new("a", 100, 100), new("new", 999999, 999999)], 14);
            checks["counter reset and hotplug do not spike"] = rate.Received == 0 && rate.Sent == 0;
            rate = network.Update([new("new", 1000199, 1000099)], 16);
            checks["adapter removal preserves remaining rates"] = rate.Received == 100 && rate.Sent == 50;
            network.Reset(); checks["resume resets network baseline"] = !network.Update([new("new", 9000000, 9000000)], 99).Ready;
            var process = new ProcessRates();
            process.Update([new(7, 123, "a", 10, 100)], 10, 4);
            checks["CPU normalized to whole PC"] = process.Update([new(7, 123, "a", 12, 200)], 12, 4)[0].Cpu == 25;
            checks["recycled PID starts a new baseline"] = process.Update([new(7, 456, "b", 1000, 200)], 14, 4)[0].Cpu == null;
            checks["GPU sums processes within engine only"] = GpuCounters.Busiest([
                ("pid_1_luid_a_phys_0_eng_0_engtype_3D", 20), ("pid_2_luid_a_phys_0_eng_0_engtype_3D", 30),
                ("pid_1_luid_a_phys_0_eng_1_engtype_Copy", 40), ("pid_3_luid_b_phys_0_eng_0_engtype_3D", 35)]) == 50;
            checks["GPU missing is unavailable"] = GpuCounters.Busiest([]) == null;
            var sensors = SensorClient.Parse(Encoding.UTF8.GetBytes("""
                {"Text":"Computer","Children":[{"Text":"CPU","Children":[
                  {"Text":"Package","SensorId":"/intelcpu/0/temperature/0","Value":"54 °C"},
                  {"Text":"Power","SensorId":"/intelcpu/0/power/0","Value":"19 W"},
                  {"Text":"Fan","SensorId":"/board/fan/0","Value":"830 RPM"},
                  {"Text":"Load","SensorId":"/cpu/load/0","Value":"10 %"}]}]}
                """));
            checks["sensors retain real units and filter non-sensors"] = sensors.Values.Count == 3 && sensors.Values[0].Value == "54 °C";
            checks["missing sensors do not become zero"] = SensorClient.Parse("{}"u8.ToArray()).Values.Count == 0;
            SensorChecks.Check(checks);
            var old = JsonSerializer.Deserialize<Settings>("{\"Crt\":false,\"Monitors\":null}")!; old.Normalize();
            checks["old settings migrate without changing CRT"] = !old.Crt && old.Monitors.Network && !old.Monitors.Terminal;
            using var live = new MonitorSampler();
            live.ReadAsync(new(true, true, true, false), CancellationToken.None).GetAwaiter().GetResult();
            Thread.Sleep(1100);
            var native = live.ReadAsync(new(true, true, true, false), CancellationToken.None).GetAwaiter().GetResult();
            checks["native network nonnegative"] = native.Network is { Ready: true, Received: >= 0, Sent: >= 0 };
            checks["native process sample includes current app"] = native.Processes.Any(p => p.Id == Environment.ProcessId && p.Bytes > 0);
            checks["native GPU is bounded or unavailable"] = native.Gpu?.Busy is null or (>= 0 and <= 100);
            checks["native GPU status"] = native.Gpu?.Status ?? "unavailable";
            if (args.Contains("--sensor-live-check")) SensorChecks.CheckLive(live, checks);
            long reads = live.Reads;
            var off = live.ReadAsync(default, CancellationToken.None).GetAwaiter().GetResult();
            checks["disabled monitors do not collect"] = live.Reads == reads && off.Network == null && off.Processes.Count == 0 && off.Gpu == null && off.Sensors == null;
        }
        catch (Exception ex) { checks["exception"] = ex.ToString(); checks["completed"] = false; }
        bool passed = checks.Values.OfType<bool>().All(v => v); checks["passed"] = passed;
        string file = Path.GetFullPath(args[index + 1]); Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        return passed ? 0 : 1;
    }
    internal static string TerminalText(LocalShellSession session)
    {
        var text = new StringBuilder();
        lock (session.Buffer.SyncRoot)
        {
            foreach (var row in session.Buffer.GetScrollback())
                foreach (var cell in row.Cells) if (!cell.Style.Flags.HasFlag(CellStyleFlags.Continuation)) text.Append(cell.Character.ToString());
            for (int y = 0; y < session.Buffer.Rows; y++)
            {
                foreach (var cell in session.Buffer.GetRow(y)) if (!cell.Style.Flags.HasFlag(CellStyleFlags.Continuation)) text.Append(cell.Character.ToString());
                text.AppendLine();
            }
        }
        return text.ToString();
    }
}

public sealed partial class ConsoleWindow
{
    internal async Task CheckMonitors(string directory, bool terminalSmoke)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, object>();
        try
        {
            Width = 1280; Height = 960;
            settings.Monitors.Enabled = true;
            settings.Monitors.GlobeConnections = false;
            settings.Monitors.Network = settings.Monitors.Processes = settings.Monitors.Gpu = true;
            settings.Monitors.Sensors = settings.Monitors.Globe = settings.Monitors.Pipes = settings.Monitors.Terminal = true;
            monitorDeck.ApplyOptions(); UpdateLayout(); monitorDeck.SeedDemo();
            boardScroll.ScrollToVerticalOffset(panels["monitors"].TranslatePoint(new Point(), board).Y); await Task.Delay(200);
            checks["enabling terminal does not launch shell"] = !monitorDeck.HasTerminal;
            foreach (string key in new[] { "network", "processes", "gpu", "sensors", "globe", "pipes", "terminal" })
            {
                var toggle = monitorDeck.Switches[key]; toggle.IsChecked = false; toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                checks[key + " can switch off"] = !monitorDeck.PanelVisible(key);
                toggle.IsChecked = true; toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            var loaded = store.Load().Monitors;
            checks["all selections saved"] = loaded.Enabled && loaded.Network && loaded.Processes && loaded.Gpu && loaded.Sensors && loaded.Globe && loaded.Pipes && loaded.Terminal;
            long runningFrames = monitorDeck.AnimationFrames; await Task.Delay(250);
            checks["visible animations advance"] = monitorDeck.AnimationFrames > runningFrames;
            var master = monitorDeck.Switches["enabled"]; master.IsChecked = false; master.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            long frames = monitorDeck.AnimationFrames; await Task.Delay(250);
            checks["master OFF stops animations and persists"] = frames == monitorDeck.AnimationFrames && !store.Load().Monitors.Enabled;
            master.IsChecked = true; master.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checks["master ON restores individual choices"] = monitorDeck.Switches.Where(p => p.Key != "enabled").All(p => p.Value.IsChecked == true);
            await monitorDeck.Globe.RefreshAsync();
            checks["globe shows explicitly marked fixture evidence"] = monitorDeck.Globe.Peers.Count == 2 && monitorDeck.Globe.Status.Contains("DEMO");
            var evidence = new GlobeWindow(monitorDeck.Globe, settings) { Owner = this };
            evidence.Show(); evidence.SelectPeer("192.0.2.10"); await Task.Delay(150);
            checks["globe evidence opens without another collection"] = evidence.IsVisible && monitorDeck.Globe.Peers.Count == 2;
            Capture(evidence, Path.Combine(directory, "globe-evidence.png"));
            evidence.CheckLogStates(checks);
            await evidence.CheckModesAsync(directory, checks, store);
            evidence.Close();
            monitorDeck.SetActive(false); frames = monitorDeck.AnimationFrames; await Task.Delay(250);
            checks["minimized state stops animation"] = frames == monitorDeck.AnimationFrames;
            monitorDeck.SetActive(true); SelectSection("system");
            checks["system pulse retains expanded view"] = panels["system"].IsVisible && !monitorDeck.IsVisible && monitorDeck.Cards.Values.All(c => !c.IsVisible);
            SelectSection("monitors"); UpdateLayout(); await Task.Delay(200);
            foreach (double width in new[] { 900d, 1280d })
            {
                Width = width; UpdateLayout();
                await Task.Delay(100); UpdateLayout();
                checks[$"cards fit width {width}"] = monitorDeck.Cards.Values.All(p => p.ActualWidth >= 230 && p.ActualWidth <= board.ActualWidth);
            }
            monitorDeck.SeedDemo(); UpdateLayout();
            var sensorText = Descendants<TextBlock>(panels["sensors"]).Select(t => t.Text).ToHashSet();
            checks["sensor panel displays supported GPU and CPU readings"] =
                new[] { "52.5 °C", "46 °C", "58 °C", "820 RPM", "34 W", "24.2 W", "DEMO" }.All(sensorText.Contains);
            monitorDeck.SetActive(false);
            Capture(board, Path.Combine(directory, "monitor-deck.png"));
            Capture(this, Path.Combine(directory, "monitor-window.png"));
            if (terminalSmoke)
            {
                monitorDeck.SetActive(true);
                boardScroll.ScrollToBottom(); UpdateLayout();
                monitorDeck.Terminal.Start(true);
                var shell = monitorDeck.Terminal.Session ?? throw new InvalidOperationException("Shell did not start");
                await Task.Delay(1000);
                shell.Write(Encoding.UTF8.GetBytes("Write-Output ('TOKU' + (6*7)); Write-Output ([string][char]0x65E5 + [char]0x672C + [char]0x8A9E); Write-Host -ForegroundColor Cyan ('COLOR' + (6*7))\r"));
                var terminalCard = panels["terminal"];
                MoveHome(terminalCard, "devices"); await SettleHome();
                checks["reorder preserves shell session"] = ReferenceEquals(shell, monitorDeck.Terminal.Session) && monitorDeck.HasTerminal && Grid.GetRow(terminalCard) == 0;
                MoveHome(terminalCard, "pipes"); await SettleHome();
                string text = "";
                for (int i = 0; i < 60; i++)
                {
                    await Task.Delay(100); text = MonitorChecks.TerminalText(shell);
                    if (text.Contains("TOKU42") && text.Contains("日本語") && text.Contains("COLOR42")) break;
                }
                checks["real PowerShell evaluates command"] = text.Contains("TOKU42");
                checks["real PowerShell Unicode output"] = text.Contains("日本語");
                checks["ANSI output decoded"] = text.Contains("COLOR42") && !text.Contains("\u001b[");
                checks["OSC clipboard access disabled"] = !((TerminalDecoder)shell.Decoder).Options.AllowClipboard;
                shell.Write("Start-Sleep -Seconds 30\r"u8); await Task.Delay(300); shell.Write(new byte[] { 3 }); await Task.Delay(300);
                shell.Write("Write-Output ('INTERRUPTED' + (6*7))\r"u8);
                for (int i = 0; i < 40 && !MonitorChecks.TerminalText(shell).Contains("INTERRUPTED42"); i++) await Task.Delay(100);
                checks["Ctrl C interrupts a running command"] = MonitorChecks.TerminalText(shell).Contains("INTERRUPTED42");
                shell.Resize(95, 14); await Task.Delay(200);
                checks["ConPTY resize"] = shell.Buffer.Columns == 95 && shell.Buffer.Rows == 14;
                Capture(this, Path.Combine(directory, "terminal-smoke.png"));
                int pid = shell.ProcessId;
                await monitorDeck.Terminal.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
                bool gone;
                try { using var process = Process.GetProcessById(pid); gone = process.HasExited; } catch (ArgumentException) { gone = true; }
                checks["stopping terminates shell"] = gone && !monitorDeck.HasTerminal;
                monitorDeck.Terminal.Start(true);
                var restarted = monitorDeck.Terminal.Session!;
                checks["terminal restarts"] = restarted.ProcessId != pid;
                await Task.Delay(700); restarted.Write("exit\r"u8);
                for (int i = 0; i < 60 && monitorDeck.HasTerminal; i++) await Task.Delay(100);
                checks["exit releases session"] = !monitorDeck.HasTerminal;
            }
            await monitorDeck.DisposeAsync(); monitorCloseReady = true;
        }
        catch (Exception ex) { checks["exception"] = ex.ToString(); checks["completed"] = false; }
        bool passed = checks.Values.OfType<bool>().All(v => v); checks["passed"] = passed;
        File.WriteAllText(Path.Combine(directory, "monitor-checks.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(passed ? 0 : 1);
    }
}

internal sealed partial class SecurityGlobe
{
    internal void SetEmptyPreview(GlobeAudit.State state)
    {
        if (!preview) throw new InvalidOperationException();
        snapshot = GlobeEvidence.Describe(new(state, []), false);
        peers = Array.Empty<GlobePeer>();
        Render();
    }
}

internal sealed partial class GlobeWindow
{
    internal async Task CheckModesAsync(string directory, Dictionary<string,object> checks, SettingsStore store)
    {
        connectionsTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await source.RefreshAsync();
        UpdateLayout();
        checks["TCP tab uses local TCP fixtures and hides audit controls"] = source.Connections &&
            source.Peers.Count == 4 && source.Peers.All(p => p.IsConnection) && source.Peers.Sum(p => p.Count) == 6 &&
            !setup.IsVisible && !setupInfo.IsVisible && logState.Text.StartsWith("TCP") &&
            list.Items.Count == 4 && list.SelectedItem == null && !detail.Text.Contains("4625");
        checks["only TCP preference persisted"] = store.Load().Monitors.GlobeConnections &&
            !File.ReadAllText(store.FilePath).Contains("192.0.2.20");
        SelectPeer("192.0.2.20");
        await Task.Delay(100);
        checks["TCP detail includes port and count without event IDs"] =
            detail.Text.Contains("443 ×2") && detail.Text.Contains("8443") && !detail.Text.Contains("ID ");
        ConsoleWindow.Capture(this, Path.Combine(directory, "globe-connections.png"));
        await source.RefreshAsync();
        checks["refresh keeps selected TCP peer"] = list.SelectedItem is ListBoxItem {Tag: GlobePeer {Address:"192.0.2.20"}};
        auditTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await source.RefreshAsync();
        UpdateLayout();
        checks["audit view restores events and clears TCP selection"] = !source.Connections &&
            !store.Load().Monitors.GlobeConnections && source.Peers.All(p => !p.IsConnection) &&
            list.SelectedItem == null && !detail.Text.Contains("8443") && list.Items.Count == 2 && logState.Text.StartsWith("SECURITY LOG");
    }

    internal void CheckLogStates(Dictionary<string,object> checks)
    {
        source.SetEmptyPreview(GlobeAudit.State.Denied);
        checks["preview never launches setup or downloads"] = !setup.IsVisible && !download.IsEnabled && source.Preview;
        string denied = detail.Text;
        checks["denied log does not ask to download data"] = denied.Contains(UiLang.T("初回設定", "Set up log access")) &&
            logState.Text.Contains(UiLang.T("読取権限", "Access denied")) && geoState.Text.Contains(UiLang.T("デモ位置", "Demo locations"));
        source.SetEmptyPreview(GlobeAudit.State.Complete);
        checks["empty snapshot clears previous access warning"] = detail.Text != denied &&
            detail.Text.Contains(UiLang.T("該当する記録", "No matching events")) && list.Items.Count == 0;
        source.SetEmptyPreview(GlobeAudit.State.TimedOut);
        checks["partial snapshot never presented as no matches"] = detail.Text.Contains(UiLang.T("時間切れ", "Time limit"));
        source.SeedDemo();
    }
}
