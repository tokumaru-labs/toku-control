using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    // Exercise the actual scroll viewer at the small capture size, without moving the user's mouse.
    async Task<bool> CheckConsoleScrollbars(Dictionary<string, object> checks)
    {
        async Task Settle()
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            boardScroll.UpdateLayout();
        }
        async Task<bool> CheckAxis(bool vertical)
        {
            string axis = vertical ? "Vertical" : "Horizontal";
            double Offset() => vertical ? boardScroll.VerticalOffset : boardScroll.HorizontalOffset;
            if (boardScroll.Template.FindName($"PART_{axis}ScrollBar", boardScroll) is not ScrollBar bar ||
                !bar.IsVisible || bar.Template.FindName("PART_Track", bar) is not Track { Thumb: Thumb thumb } ||
                thumb.ActualWidth <= 0 || thumb.ActualHeight <= 0) return false;
            bool themed = thumb.Template.FindName("Grip", thumb) is System.Windows.Shapes.Path;
            if (!themed || bar.Template.FindName("More", bar) is not RepeatButton arrow ||
                bar.Template.FindName("PageMore", bar) is not RepeatButton page) return false;
            async Task<bool> Advance(RepeatButton button)
            {
                double before = Offset();
                if (button.Command is not RoutedCommand command) return false;
                command.Execute(button.CommandParameter, button);
                await Settle();
                return Offset() > before;
            }
            bool line = await Advance(arrow);
            bool step = await Advance(page);
            boardScroll.ScrollToHome();
            await Settle();
            double dx = vertical ? 0 : 15, dy = vertical ? 15 : 0;
            thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            thumb.RaiseEvent(new DragDeltaEventArgs(dx, dy) { RoutedEvent = Thumb.DragDeltaEvent });
            thumb.RaiseEvent(new DragCompletedEventArgs(dx, dy, false) { RoutedEvent = Thumb.DragCompletedEvent });
            await Settle();
            bool drag = Offset() > 0;
            checks["scroll" + axis] = new { themed, line, page = step, drag };
            return line && step && drag;
        }

        if (SystemParameters.HighContrast) return !Resources.Contains("ConsoleViewport");
        boardScroll.ScrollToHome();
        await Settle();
        boardScroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.MouseWheelEvent });
        await Settle();
        bool wheel = boardScroll.VerticalOffset > 0;
        checks["scrollWheel"] = wheel;
        boardScroll.ScrollToHome();
        await Settle();
        bool down = await CheckAxis(true);
        SelectSection("system"); // The full system view keeps two readable detail columns.
        await Settle();
        bool right = await CheckAxis(false);
        SelectSection("local");
        boardScroll.ScrollToHome();
        await Settle();
        return wheel && down && right && boardScroll.HorizontalOffset == 0 && boardScroll.VerticalOffset == 0;
    }

    public async Task LayoutChecks(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, bool>();
        try
        {
            settings.Monitors.Enabled = settings.Monitors.Sensors = settings.Monitors.Globe = true;
            monitorDeck.ApplyOptions();
            foreach (var size in new[] { (1320, 860), (1480, 880), (1366, 728), (1214, 760), (1080, 740), (900, 630), (720, 500) })
            {
                (Width, Height) = size;
                await SettleHome();
                await Task.Delay(100);
                var visible = panels.Values.Where(p => p.IsVisible).ToArray();
                var bounds = visible.Select(p => new Rect(p.TranslatePoint(new Point(), this), p.RenderSize)).ToArray();
                string key = $"{size.Item1}x{size.Item2}";
                checks[key + " no overlapping cards"] = bounds.All(r => r.Width > 0 && r.Height > 0) &&
                    !bounds.SelectMany((a, i) => bounds.Skip(i + 1).Select(b => Rect.Intersect(a, b))).Any(r => !r.IsEmpty && r.Width > 1 && r.Height > 1);
                checks[key + " one console"] = OneConsole() && boardScroll.ScrollableWidth < 1 && panels.Values.All(c => c.Parent == board);
                checks[key + " instruments fit"] = new FrameworkElement[] { clock!, minuteWheel, resetRest, leftPeak, rightPeak, startPomo, crtControls["RGB EDGE"].Value }.All(element =>
                {
                    var owner = panels.Values.Single(m => m.IsAncestorOf(element));
                    var rect = element.TransformToAncestor(owner).TransformBounds(new Rect(element.RenderSize));
                    return rect.Width > 0 && rect.Height > 0 && rect.Left >= 0 && rect.Right <= owner.ActualWidth && rect.Bottom <= owner.ActualHeight;
                });
                Capture(this, Path.Combine(directory, "home-" + key + ".png"));
                clockTheme.SelectedIndex = 1;
                panels["clock"].UpdateLayout();
                checks[key + " TRACE spacing"] = TraceRowsFit();
                clockTheme.SelectedIndex = 0;
                foreach (var id in HomeLayout.Primary)
                {
                    var card = panels[id];
                    RevealCard(card.Key); await SettleHome();
                    checks[key + " reachable " + card.Key] = InHomeViewport(card);
                }
                SelectSection("local"); await SettleHome();
            }
            Width = 1214; Height = 860; settings.TextSize = 14; ApplyAll();
            await SettleHome();
            checks["large labels leave controls reachable"] = new FrameworkElement[] { resetRest, startRest, mute, setOutput, raw, rightPeak, editHome }.All(control =>
            {
                var parent = panels.Values.FirstOrDefault(p => p.IsAncestorOf(control));
                if (parent == null) return control.TranslatePoint(new Point(), this).X > 0;
                var rect = control.TransformToAncestor(parent).TransformBounds(new Rect(control.RenderSize));
                return rect.Width > 0 && rect.Left >= 0 && rect.Right <= parent.ActualWidth && rect.Bottom <= parent.ActualHeight;
            });
            Capture(this, Path.Combine(directory, "large-labels.png"));
            clockTheme.SelectedIndex = 1;
            SelectSection("clock"); await SettleHome();
            checks["large labels in TRACE detail"] = TraceRowsFit();
            Capture(panels["clock"], Path.Combine(directory, "trace-wide.png"));
            SelectSection("local"); clockTheme.SelectedIndex = 0;
            settings.TextSize = 12; ApplyAll();
            Width = 1480; Height = 880; await SettleHome();
            ClickHome(editHome);
            MoveHome(panels["sensors"], "devices");
            MoveHome(panels["audio"], "devices");
            await SettleHome();
            Capture(this, Path.Combine(directory, "edit-home.png"));
            checks["display matches order"] = Order.Main.Take(3).SequenceEqual(["sensors", "audio", "devices"]) &&
                panels["sensors"].TranslatePoint(new Point(), board).X < panels["audio"].TranslatePoint(new Point(), board).X;
            var order = Order.Main.ToArray();
            Width = 730; await SettleHome();
            Width = 1480; await SettleHome();
            checks["resizing keeps custom order"] = Order.Main.SequenceEqual(order) && Grid.GetRow(panels["sensors"]) == 0 && OneConsole();
            ClickHome(editHome);
            ResetOrder(); await SettleHome();
            Capture(panels["clock"], Path.Combine(directory, "clock-reference.png"));
            Capture(this, Path.Combine(directory, "arrangement.png"));
        }
        catch (Exception ex)
        {
            checks["no exception"] = false;
            File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString());
        }
        checks["passed"] = checks.Values.All(v => v);
        File.WriteAllText(Path.Combine(directory, "layout-checks.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(checks["passed"] ? 0 : 1);
    }
}
