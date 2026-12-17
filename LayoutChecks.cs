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
        bool down = await CheckAxis(true), right = await CheckAxis(false);
        boardScroll.ScrollToHome();
        await Settle();
        return wheel && down && right && boardScroll.HorizontalOffset == 0 && boardScroll.VerticalOffset == 0;
    }

    public async Task LayoutChecks(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, object>();
        try
        {
            await Task.Delay(400);
            void Click(string name) => Descendants<Button>(Layout).First(b => AutomationProperties.GetAutomationId(b) == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Rect[] Bounds() => new[] { WindowPlacement.NativeBounds(this) }.Concat(new[] { "clock", "meter", "crt" }.Select(k => WindowPlacement.NativeBounds(modules[k]))).ToArray();
            bool Separate() => Bounds().SelectMany((a, i) => Bounds().Skip(i + 1).Select(b => !a.IntersectsWith(b))).All(v => v);
            bool RectangleOutline(Rect[] r) => r.Skip(1).All(w => w.X == r[1].X && w.Width == r[1].Width)
                && r[1].Y == r[0].Y && r[3].Bottom == r[0].Bottom && r[1].X > r[0].Right
                && r[2].Y > r[1].Bottom && r[3].Y > r[2].Bottom;
            object[] Describe() => Bounds().Select(r => (object)new { r.X, r.Y, r.Width, r.Height }).ToArray();
            Click("SHOW ALL"); await Task.Delay(200);
            checks["showAllNoOverlap"] = Separate(); checks["showAllBounds"] = Describe();
            checks["equalWidthVerticalStackAndRectangle"] = RectangleOutline(Bounds());
            var work = WindowPlacement.WorkArea(this);
            checks["allInsideCurrentWorkArea"] = Bounds().All(work.Contains);
            checks["workArea"] = new { work.X, work.Y, work.Width, work.Height };
            var original = Bounds();
            Click("SHOW ALL"); await Task.Delay(150);
            checks["repeatLayoutStable"] = original.SequenceEqual(Bounds());
            Click("GRID"); await Task.Delay(150);
            checks["gridNoOverlap"] = Separate() && RectangleOutline(Bounds());
            Click("HIDE ALL"); Click("SHOW ALL"); await Task.Delay(150);
            checks["hiddenModulesRestored"] = modules.Values.All(w => w.IsVisible && w.WindowState == WindowState.Normal) && Separate();
            modules["meter"].Topmost = true; modules["meter"].WindowState = WindowState.Minimized;
            modules["crt"].Close(); Click("RECALL"); await Task.Delay(150);
            checks["recallRestoresMinimizedAndClosed"] = modules.Values.All(w => w.IsVisible && w.WindowState == WindowState.Normal) && Separate();
            checks["pinPreserved"] = modules["meter"].Topmost; modules["meter"].Topmost = false;
            WindowState = WindowState.Maximized; Click("SHOW ALL"); await Task.Delay(150);
            checks["maximizedMainRestoredForLayout"] = WindowState == WindowState.Normal && Separate();
            foreach (var window in modules.Values.Prepend(this))
            {
                store.Load().Windows.TryGetValue(window.Key, out var saved); var actual = WindowPlacement.NativeBounds(window);
                checks[window.Key + "PlacementSaved"] = saved != null && Math.Abs(saved.X - actual.X) < 2 && Math.Abs(saved.Y - actual.Y) < 2;
                var dpi = VisualTreeHelper.GetDpi(window);
                checks[window.Key + "SizeSaved"] = saved != null && saved.Width.HasValue && saved.Height.HasValue
                    && Math.Abs(saved.Width.Value * dpi.DpiScaleX - actual.Width) < 2 && Math.Abs(saved.Height.Value * dpi.DpiScaleY - actual.Height) < 2;
            }
            var savedFrames = Bounds(); var savedMain = store.Load().Windows["main"];
            Width = 800; Height = 600; WindowPlacement.Place(this, savedMain);
            modules["crt"].Close(); ShowModule("crt", false); await Task.Delay(150);
            checks["savedSizesRestoreRectangle"] = Bounds().SequenceEqual(savedFrames) && RectangleOutline(Bounds());
            var savedConsole = new WindowPosition(31, 15, false, 1280, 1032);
            var clamped = new Rect(31, 0, 1280, 1032);
            var docked = new WindowPosition(1323, 239, true, 420, 182);
            var parked = new WindowPosition(2050, 720, false, 420, 182);
            checks["clampedMainRestoresAttachedMeter"] =
                ModuleLayout.Restore(savedConsole, docked, clamped, 1) == (docked with { Y = 224 });
            checks["clampedMainLeavesParkedMeterInPlace"] =
                ModuleLayout.Restore(savedConsole, parked, clamped, 1) == parked;
            checks["dockedMeterOnScaledMonitor"] =
                ModuleLayout.Restore(savedConsole with { Scale = 1 }, docked, new Rect(0, 0, 1920, 1548), 1.5)
                    == (docked with { X = 1938, Y = 336 });
            checks["savedDockDoesNotChangeOnSameScreen"] =
                ModuleLayout.Restore(savedConsole, docked, new Rect(31, 15, 1280, 1032), 1) == docked;
            var mixedMain = new WindowPosition(0, 0, false, 1080, 740, 1.5);
            var mixedFrame = new Rect(0, 0, 1620, 1110);
            var leftClock = new WindowPosition(-438, 0, false, 420, 212, 1);
            var topMeter = new WindowPosition(0, -200, true, 420, 182, 1);
            checks["mixedDpiLeftClockKeepsItsOwnWidth"] =
                ModuleLayout.Restore(mixedMain, leftClock, mixedFrame, 1.5) == leftClock;
            checks["mixedDpiTopMeterKeepsItsOwnHeight"] =
                ModuleLayout.Restore(mixedMain, topMeter, mixedFrame, 1.5) == topMeter;
            checks["mixedDpiShiftKeepsLeftGutter"] =
                ModuleLayout.Restore(mixedMain, leftClock, new Rect(12, 0, 1620, 1110), 1.5) == (leftClock with { X = -426 });
            CheckGroupDrag(checks);
            (string Key, Size Size)[] sizes = [("clock", new(420, 212)), ("meter", new(420, 182)), ("crt", new(420, 430))];
            void Scenario(string name, Rect area, double scale, string mode)
            {
                var plan = ModuleLayout.Calculate(area, new Point(area.Right - 200, area.Bottom - 100), new Size(1080 * scale, 740 * scale), new Size(720 * scale, 500 * scale), sizes.Select(m => (m.Key, new Size(m.Size.Width * scale, m.Size.Height * scale))).ToArray(), 12 * scale);
                checks[name] = plan != null && plan.Mode == mode && plan.Frames.Values.All(area.Contains)
                    && plan.Frames.Values.SelectMany((a, i) => plan.Frames.Values.Skip(i + 1).Select(b => !a.IntersectsWith(b))).All(v => v)
                    && plan.Frames["main"].Width >= 720 * scale && plan.Frames["main"].Height >= 500 * scale
                    && RectangleOutline(new[] { "main", "clock", "meter", "crt" }.Select(k => plan.Frames[k]).ToArray());
            }
            Scenario("wideScreenUsesRightStack", new(0, 0, 2560, 1400), 1, "STACK");
            Scenario("fullHdUsesRightStack", new(0, 0, 1920, 1040), 1, "STACK");
            Scenario("narrowTallScreenKeepsRectangle", new(0, 0, 1366, 900), 1, "STACK");
            Scenario("negativeMonitorOrigin", new(-1920, -200, 1920, 1040), 1, "STACK");
            Scenario("scaledPhysicalSizes", new(0, 0, 3840, 2100), 1.5, "STACK");
            checks["shortScreenDoesNotFallBackToHorizontal"] = ModuleLayout.Calculate(new(0, 0, 1366, 728), new(0, 0), new(1080, 740), new(720, 500), sizes, 12) == null;
            checks["impossibleLayoutReported"] = ModuleLayout.Calculate(new(0, 0, 800, 600), new(0, 0), new(1080, 740), new(720, 500), sizes, 12) == null;
            slowTimer.Stop(); clock!.SetTime(new DateTime(2026, 10, 21, 10, 6, 20));
            await Task.Delay(100);
            Capture(modules["clock"], Path.Combine(directory, "clock-reference.png"));
            CaptureArrangement(Path.Combine(directory, "arrangement.png"));
            checks["passed"] = checks.Values.OfType<bool>().All(v => v);
            File.WriteAllText(Path.Combine(directory, "layout-checks.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            Application.Current.Shutdown(checks["passed"] is true ? 0 : 1);
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString()); Application.Current.Shutdown(1); }
    }

    // Render the actual WPF window visuals at their measured native positions.
    // This is a layout proof, not a desktop screenshot containing other apps.
    void CaptureArrangement(string path)
    {
        var windows = new[] { this }.Cast<RetroWindow>().Concat(new[] { "clock", "meter", "crt" }.Select(k => modules[k])).ToArray();
        var frames = windows.Select(WindowPlacement.NativeBounds).ToArray();
        double left = frames.Min(r => r.Left), top = frames.Min(r => r.Top);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Retro.Background, null, new Rect(0, 0, frames.Max(r => r.Right) - left, frames.Max(r => r.Bottom) - top));
            for (int i = 0; i < windows.Length; i++)
            {
                windows[i].UpdateLayout(); var frame = frames[i]; frame.Offset(-left, -top);
                dc.DrawRectangle(new VisualBrush((Visual)windows[i].Content) { Stretch = Stretch.Fill }, null, frame);
            }
        }
        var bitmap = new RenderTargetBitmap((int)(frames.Max(r => r.Right) - left), (int)(frames.Max(r => r.Bottom) - top), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path); encoder.Save(output);
    }
}
