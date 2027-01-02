using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    static void ClickHome(ButtonBase button)
    {
        if (!button.IsEnabled) throw new InvalidOperationException("Disabled: " + AutomationProperties.GetAutomationId(button));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    async Task SettleHome()
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        UpdateLayout();
    }

    bool OneConsole() => Application.Current.Windows.Cast<Window>().Count(w => w.IsVisible) == 1 &&
        panels.Values.All(c => Window.GetWindow(c) == this);

    public async Task ModuleChecks(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, bool>();
        try
        {
            Width = 1024; Height = 720;
            await SettleHome();
            // The desktop can constrain the native window. Exercise both logical
            // sizes through WPF without changing the user's display settings.
            async Task PreviewSize(double width, double height)
            {
                Surface.LayoutTransform = new ScaleTransform(ActualWidth / width, ActualHeight / height);
                await SettleHome();
            }
            var audioCard = panels["audio"];
            var clockCard = panels["clock"];
            await PreviewSize(1024, 720);
            checks["two columns wrap clock and CRT"] = board.ColumnDefinitions.Count == 2 &&
                Grid.GetColumn(clockCard) == 0 && Grid.GetRow(clockCard) == 1 &&
                Grid.GetColumn(panels["crt"]) == 1 && Grid.GetRow(panels["crt"]) == 2;
            await PreviewSize(1320, 860);
            checks["wide home has three columns"] = board.ColumnDefinitions.Count == 3;
            checks["one board and one console"] = OneConsole() && panels.Values.All(c => c.Parent == board) &&
                !panels.ContainsKey("meter") && !nav.ContainsKey("meter") && panels.Count == 14;
            checks["meter is part of output controls"] = audioCard.IsAncestorOf(leftPeak) && audioCard.IsAncestorOf(rightPeak) &&
                audioCard.IsAncestorOf(setOutput) && audioCard.IsAncestorOf(volumeSlider) && audioCard.IsAncestorOf(mute);
            checks["clock and CRT share main grid"] = clockCard.IsVisible && panels["crt"].IsVisible &&
                Grid.GetRow(clockCard) == 0 && Grid.GetRow(panels["crt"]) == 1;
            ClickHome(editHome);
            checks["accessible edit controls"] = editingHome && homeOptions.IsVisible && audioCard.Arrows.IsVisible && !panels["devices"].Previous.IsEnabled;
            void Toggle(string id)
            {
                var choice = homeChoices[id];
                choice.IsChecked = choice.IsChecked != true;
                ClickHome(choice);
            }
            Toggle("audio");
            checks["hidden audio remembers choice"] = !leftPeak.IsVisible && store.Load().Home.Hidden.SequenceEqual(["audio"]);
            long samples = PeakSamples;
            await Task.Delay(200);
            checks["hidden meter idle"] = samples == PeakSamples;
            Toggle("audio"); await SettleHome(); await Task.Delay(250);
            checks["meter reuses live controls"] = PeakSamples > samples && ReferenceEquals(audioCard, panels["audio"]) && audioCard.IsVisible;
            ClickHome(audioCard.Previous); await SettleHome();
            checks["arrow moves and persists"] = Grid.GetColumn(audioCard) == 0 && store.Load().Home.Main[0] == "audio";
            ClickHome(audioCard.Next); await SettleHome();
            checks["reverse arrow preserves order"] = store.Load().Home.Main.SequenceEqual(HomeLayout.Defaults);
            var target = panels["audio"];
            var point = target.TranslatePoint(new Point(50, 45), this);
            checks["drop hits body as well as handle"] = CardAt(panels["devices"], point) == target &&
                CardAt(panels["devices"], new(-2, 40)) == null;
            settings.Monitors.Enabled = settings.Monitors.Sensors = true;
            monitorDeck.ApplyOptions();
            var sensor = panels["sensors"];
            MoveHome(sensor, "devices"); await SettleHome();
            checks["sensor promoted to first slot"] = Grid.GetRow(sensor) == 0 && Grid.GetColumn(sensor) == 0 &&
                InHomeViewport(sensor) && store.Load().Home.Main[0] == "sensors";
            checks["switches fill partial row"] = Grid.GetRow(panels["monitors"]) == Grid.GetRow(panels["crt"]) &&
                Grid.GetColumnSpan(panels["monitors"]) == 2;
            var toggle = monitorDeck.Switches["sensors"];
            toggle.IsChecked = false; ClickHome(toggle);
            checks["disabled sensor retains position"] = !sensor.IsVisible && Order.Main[0] == "sensors";
            toggle.IsChecked = true; ClickHome(toggle);
            await SettleHome();
            checks["restored sensor retains position"] = sensor.IsVisible && Grid.GetRow(sensor) == 0;
            MoveHome(clockCard, "audio"); await SettleHome();
            checks["clock moves as a single card"] = Grid.GetColumn(clockCard) == 2 && clockCard.IsAncestorOf(startRest) && OneConsole();
            ClickHome(editHome);
            ClickHome(nav["clock"]); await SettleHome();
            checks["left clock shortcut keeps same instance"] = section == "clock" && startRest.IsVisible && !audioCard.IsVisible && OneConsole();
            ClickHome(nav["crt"]); await SettleHome();
            checks["left CRT shortcut expands preview"] = section == "crt" && crtPreview.IsVisible && crtControls.Count == 5 && OneConsole();
            ClickHome(nav["audio"]); await SettleHome();
            checks["output view includes meter"] = section == "audio" && InHomeViewport(leftPeak) && !crtPreview.IsVisible;
            ClickHome(nav["local"]); await SettleHome();
            checks["returning home keeps layout"] = Order.Main[0] == "sensors" && Grid.GetColumn(clockCard) == 2 && sensor.IsVisible;
            await PreviewSize(1024, 720);
            checks["narrow home keeps reordered cards"] = board.ColumnDefinitions.Count == 2 &&
                Grid.GetRow(clockCard) == 1 && Grid.GetColumn(clockCard) == 0 &&
                Grid.GetRow(sensor) == 0 && Grid.GetColumn(sensor) == 0 && sensor.IsVisible;
            await PreviewSize(1320, 860);
            checks["wide home restores reordered cards"] = board.ColumnDefinitions.Count == 3 &&
                Grid.GetRow(clockCard) == 0 && Grid.GetColumn(clockCard) == 2 && OneConsole();
            boardScroll.ScrollToBottom(); await SettleHome();
            samples = PeakSamples; await Task.Delay(180);
            checks["offscreen meter idle"] = !InHomeViewport(leftPeak) && PeakSamples == samples;
            boardScroll.ScrollToHome(); await SettleHome();
            ClickHome(pinHome); checks["one pin affects console"] = Topmost && store.Load().Windows["home"].Pin;
            ClickHome(pinHome);
            WindowState = WindowState.Minimized;
            samples = PeakSamples;
            await Task.Delay(220);
            checks["minimize stops sampling"] = PeakSamples == samples && OneConsole();
            WindowState = WindowState.Normal;
            await SettleHome();
            ClickHome(editHome);
            Toggle("clock");
            double bloom = settings.Bloom = .14;
            ClickHome(Descendants<Button>(homeOptions).Single(b => AutomationProperties.GetAutomationId(b) == "RESET ORDER"));
            await SettleHome();
            var saved = store.Load();
            checks["reset restores order only"] = saved.Home.Main.SequenceEqual(HomeLayout.Defaults) && saved.Home.Hidden.SequenceEqual(["clock"]) &&
                saved.Monitors.Sensors && saved.Bloom == bloom && !clockCard.IsVisible;
            Toggle("clock"); ClickHome(editHome); await SettleHome();
            checks["no duplicate controls"] = Descendants<HomeCard>(this).Distinct().Count() == 14 && OneConsole();
            foreach (string id in HomeLayout.Primary) Capture(panels[id], Path.Combine(directory, id + ".png"));
        }
        catch (Exception ex)
        {
            checks["no exception"] = false;
            File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString());
        }
        checks["passed"] = checks.Values.All(v => v);
        File.WriteAllText(Path.Combine(directory, "module-checks.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(checks["passed"] ? 0 : 1);
    }
}
