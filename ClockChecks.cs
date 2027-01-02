using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TokuControl;

internal sealed class RestCheckTime : TimeProvider
{
    TimeSpan elapsed;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => elapsed.Ticks;
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 1, 2, 23, 50, 0, TimeSpan.Zero) + elapsed;
    public void Add(TimeSpan delta) => elapsed += delta;
}

public sealed partial class ConsoleWindow
{
    bool TraceRowsFit()
    {
        var card = panels["clock"];
        Rect Box(FrameworkElement view) => view.TransformToAncestor(card).TransformBounds(new Rect(view.RenderSize));
        var digits = Box(clock!);
        var status = Box(traceConsole);
        return clock!.IsVisible && traceConsole.IsVisible && !clockDate!.IsVisible &&
            digits.Height >= 32 && status.Top - digits.Bottom >= 7 && status.Height >= 25 &&
            Box(minuteWheel).Top - status.Bottom >= 3 && Box(timerBar).Bottom <= Box(card.Footer).Top &&
            status.Left >= 0 && status.Right <= card.ActualWidth;
    }

    internal async Task CheckRestClock(string directory, RestCheckTime time)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, bool>(); string? error = null;
        try
        {
            await Task.Delay(150); var w = panels["clock"]; w.UpdateLayout();
            void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Wheel(int delta) => minuteWheel.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 1, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            var journal = new HackerJournal(Path.Combine(store.DirectoryPath, "nemumaru-preview"));
            checks["new room and prepared local art"] = rest.Growth.Days == 0 && room.Source == HackerScenes.Value[0] && HackerScenes.Value.Distinct().Count() == 4;
            checks["compact clock, art and controls visible"] = w.ActualWidth >= 330 && w.ActualHeight >= 212 && Window.GetWindow(w) == this && room.ActualHeight > 90 &&
                new FrameworkElement[] { room, roomLabel, clockTheme, clock!, clockDate!, minuteWheel, startRest, resetRest, timerBar }.All(el =>
                {
                    var rect = el.TransformToAncestor(w).TransformBounds(new Rect(new Size(el.ActualWidth, el.ActualHeight)));
                    return rect.Width > 0 && rect.Height > 0 && rect.Left >= 0 && rect.Right <= w.ActualWidth && rect.Top >= 0 && rect.Bottom <= w.ActualHeight;
                });
            minuteWheel.Value = 5; Wheel(-60); Wheel(-60); bool ten = minuteWheel.Value == 10;
            Wheel(-120);
            checks["high resolution wheel selects 5,10,15 without starting"] = ten && minuteWheel.Value == 15 && !rest.Running;
            minuteWheel.Value = 120; Wheel(-120); bool bounded = minuteWheel.Value == 120;
            minuteWheel.Value = 5; Wheel(120); checks["wheel stays in range"] = bounded && minuteWheel.Value == 5;
            void KeyPress(Key key) => minuteWheel.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(minuteWheel), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            KeyPress(System.Windows.Input.Key.Down); bool keyTen = minuteWheel.Value == 10; KeyPress(System.Windows.Input.Key.Home);
            checks["keyboard selects without starting"] = keyTen && minuteWheel.Value == 5 && !rest.Running;
            double roomHeight = clock!.ActualHeight;
            clockTheme.SelectedIndex = 1; w.UpdateLayout();
            checks["TRACE separates the time, prompt and timer at rest"] = TraceRowsFit() &&
                clock.ActualHeight < roomHeight && traceConsole.Prompt == "toku> trace.status";
            Capture(w, Path.Combine(directory, "clock-trace-ready.png"));
            Click(startRest); var initialPrompt = traceConsole.Prompt;
            await Task.Delay(420);
            checks["first start types once"] = !SystemParameters.ClientAreaAnimation ||
                traceConsole.Prompt.StartsWith("toku> rest") && traceConsole.Prompt != initialPrompt;
            clockTheme.SelectedIndex = 0; time.Add(TimeSpan.FromMinutes(2)); Tick();
            MoveHome(w, "devices"); await SettleHome();
            checks["moving the clock preserves a running break"] = ReferenceEquals(w, panels["clock"]) && Grid.GetColumn(w) == 0 &&
                rest.Running && rest.Remaining == TimeSpan.FromMinutes(3) && store.Load().Home.Main[0] == "clock";
            ResetOrder(); await SettleHome();
            checks["remaining time, visual bar and running controls"] = remaining.Text.Contains("03:00") && Math.Abs(timerBar.Value - .4) < .001 && !minuteWheel.IsEnabled && !startRest.IsEnabled;
            clockTheme.SelectedIndex = 1;
            checks["TRACE selection preserves the running timer and growth"] = rest.Running && remaining.Text.Contains("03:00") &&
                minuteWheel.Value == 5 && journal.Read().Days == 0 && clockRadar!.IsVisible && !room.IsVisible && store.Load().ClockTrace;
            w.UpdateLayout();
            checks["TRACE console fits the running clock"] = TraceRowsFit() && traceConsole.ActualWidth > 170;
            Capture(w, Path.Combine(directory, "clock-trace-running.png"));
            checks["returning to TRACE does not replay an old start"] = !traceConsole.Animating && traceConsole.Prompt == "toku> rest.start 5m";
            Click(traceMotion);
            checks["motion off reveals the full command and actual timer"] = !traceConsole.Animating &&
                traceConsole.Prompt == "toku> rest.start 5m" && traceConsole.Reply.Contains("LEFT 03:00") &&
                !store.Load().ClockCodeMotion && remaining.Text.Contains("03:00");
            Click(traceMotion);
            SetHomeVisible("clock", false);
            checks["hidden clock stops typing"] = !traceConsole.Animating;
            SetHomeVisible("clock", true); w.UpdateLayout();
            clockTheme.SelectedIndex = 0; w.UpdateLayout();
            checks["room restores clock size, date and hides the console"] = !traceConsole.IsVisible &&
                !traceConsole.Animating && !traceMotion.IsVisible && clock.ActualHeight == roomHeight && clockDate!.IsVisible;
            checks["room can be restored while running"] = rest.Running && room.Source == HackerScenes.Value[0] && !store.Load().ClockTrace;
            Capture(w, Path.Combine(directory, "clock-running.png"));
            Click(resetRest); checks["reset gives no growth"] = !rest.Running && rest.Growth.Days == 0 && journal.Read().Days == 0;
            Click(startRest); SetHomeVisible("clock", false); time.Add(TimeSpan.FromMinutes(5)); Tick(); Tick();
            checks["hidden clock credits one completion"] = rest.Finished && journal.Read().Days == 1;
            SetHomeVisible("clock", true); Tick(); w.UpdateLayout();
            checks["room changes after first finished break"] = room.Source == HackerScenes.Value[1] && roomLabel.Text.Contains("001");
            Capture(w, Path.Combine(directory, "clock-room.png"));
            clockTheme.SelectedIndex = 1; w.UpdateLayout();
            checks["TRACE shares the earned day"] = rest.Growth.Days == 1 && journal.Read().Days == 1 &&
                clockRadar!.IsVisible && !room.IsVisible && roomLabel.Text.Contains("STAGE 2/4 · 1日");
            await Task.Delay(1900);
            checks["finished timer returns the earned node and then rests"] = traceConsole.Prompt == "toku> rest.result" &&
                traceConsole.Reply.Contains("COMPLETE  /  STAGE 02") && !traceConsole.Animating;
            checks["TRACE completion keeps status clear of the time"] = TraceRowsFit();
            Capture(w, Path.Combine(directory, "clock-trace.png"));
            Click(startRest); Click(resetRest);
            await Task.Delay(1900);
            checks["a rapid start and cancel replaces the unfinished command"] = traceConsole.Prompt == "toku> rest.cancel" &&
                traceConsole.Reply.Contains("CANCELLED") && !traceConsole.Animating && journal.Read().Days == 1;
            Click(detailToggle); w.UpdateLayout();
            var runs = rest.History.Runs;
            checks["real runs produce a stable detail graph and transcript"] = traceDetails.IsVisible && !clockOverview.IsVisible &&
                runs.Select(r => (r.Target, r.Elapsed, r.State)).SequenceEqual(new[]{ (300,120,"CUT"), (300,300,"DONE"), (300,0,"CUT") });
            Capture(w, Path.Combine(directory, "clock-detail.png"));
            int revision = rest.History.Revision; Tick(); Tick();
            checks["idle ticks do not add history"] = revision == rest.History.Revision;
            Click(detailToggle); w.UpdateLayout();
            checks["return from detail restores controls"] = startRest.IsVisible && !traceDetails.IsVisible;
            var boundedHistory = new TraceHistory();
            for (int i = 0; i < 9; i++) { boundedHistory.Start(300); boundedHistory.Finish(i, false); }
            checks["history retains the last six attempts"] = boundedHistory.Runs.Select(r=>r.Number).SequenceEqual(Enumerable.Range(4,6));
            // Cross midnight during this second timer. Closing only the clock must not cancel it.
            Click(startRest); SetHomeVisible("clock", false); time.Add(TimeSpan.FromMinutes(5)); Tick(); SetHomeVisible("clock", true);
            checks["reopened clock retains TRACE"] = clockTheme.SelectedIndex == 1 && clockRadar!.IsVisible && !room.IsVisible && store.Load().ClockTrace;
            checks["closed module continues; date is the scheduled finish day"] = rest.Growth.Days == 2 && journal.Read().LastDay == new DateOnly(2026, 1, 3) && !rest.Running;
            Click(startRest); time.Add(TimeSpan.FromMinutes(5)); Tick();
            checks["two sessions on same local day count once"] = rest.Growth.Days == 2;
            time.Add(TimeSpan.FromDays(2)); Tick();
            checks["idle days do not increase or erase growth"] = rest.Growth.Days == 2 && journal.Read().Days == 2;
            var future = new DateOnly(2026, 1, 8);
            await Task.WhenAll(Task.Run(() => journal.Complete(future)), Task.Run(() => new HackerJournal(Path.Combine(store.DirectoryPath, "nemumaru-preview")).Complete(future)));
            checks["two writers share one daily credit and reload it"] = journal.Read().Days == 3;
            checks["art milestones"] = new[] { 0, 1, 6, 7, 29, 30, 365 }.Select(d => new HackerGrowth(d).Scene).SequenceEqual(new[] { 0, 1, 1, 2, 2, 3, 3 });
            string broken = Path.Combine(store.DirectoryPath, "blocked-journal"); File.WriteAllText(broken, "fixture");
            var failed = new HackerRest(new HackerJournal(broken), time); failed.Start(5); time.Add(TimeSpan.FromMinutes(5)); failed.Advance();
            checks["failed save remains pending, no false growth"] = failed.PendingSave && failed.Growth.Days == 0 && failed.Warning != null && !failed.Start(5);
            checks["persistent failure prevents silent exit"] = !failed.PrepareToExit() && failed.PendingSave;
            var originalDay = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            File.Delete(broken);
            var otherWindow = new HackerJournal(broken);
            otherWindow.Complete(originalDay.AddDays(1));
            checks["exit retries original date even after a newer completion"] = failed.PrepareToExit() && !failed.PendingSave && failed.Growth.Days == 2 &&
                failed.Growth.EarnedDates!.Contains(originalDay) && otherWindow.Read().LastDay == originalDay.AddDays(1);
            failed.RetrySave();
            checks["late retry cannot double credit"] = otherWindow.Complete(originalDay).Days == 2;
            byte[] MandalaFrame(int day)
            {
                var art = new NightMandala(); art.SetDays(day);
                art.Measure(new Size(256,256)); art.Arrange(new Rect(0,0,256,256)); art.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(256,256,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(art);
                byte[] data = new byte[256*256*4]; bitmap.CopyPixels(data,256*4,0); return data;
            }
            var seed = MandalaFrame(0); var firstDay = MandalaFrame(1); var mature = MandalaFrame(365);
            int center = (128*256+128)*4;
            int hiddenCornerAlpha = (12*256+12)*4+3;
            checks["unearned paint is transparent until revealed"] = seed[hiddenCornerAlpha] == 0 &&
                firstDay[hiddenCornerAlpha] == 0 && mature[hiddenCornerAlpha] == 255;
            checks["painting reveals the center at rest day zero"] = seed.AsSpan(center,4).SequenceEqual(mature.AsSpan(center,4)) &&
                seed[center]+seed[center+1]+seed[center+2] > 60;
            checks["painted regions grow from the first day to the completed work"] = !seed.SequenceEqual(firstDay) &&
                !firstDay.SequenceEqual(mature) && MandalaFrame(364).Where((value,i)=>value!=mature[i]).Any();
            // An independent timer keeps the legacy midnight scenarios above unchanged.
            var cycleTime = new RestCheckTime();
            var cycleJournal = new HackerJournal(Path.Combine(store.DirectoryPath, "cycle-check"));
            var cycle = new HackerRest(cycleJournal, cycleTime); cycle.Load();
            checks["cycle starts opt-in with twenty minutes focus"] = cycle.StartPomodoro() && cycle.Focusing && cycle.Remaining.TotalMinutes == 20 && cycle.History.Runs.Count == 0;
            cycleTime.Add(TimeSpan.FromSeconds(1202)); cycle.Advance();
            checks["automatic five-minute break anchored to boundary"] = !cycle.Focusing && cycle.Cycling && cycle.Remaining.TotalSeconds == 298 && cycle.Growth.Days == 0;
            cycleTime.Add(TimeSpan.FromSeconds(298)); cycle.Advance(); cycle.Advance();
            checks["complete cycle credits one round and starts focus"] = cycle.Focusing && cycle.TodayRounds == 1 && cycle.Growth.Days == 1;
            cycleTime.Add(TimeSpan.FromMinutes(20)); cycle.Advance(); cycleTime.Add(TimeSpan.FromMinutes(5)); cycle.Advance();
            checks["two rounds share one growth day and survive reload"] = cycle.TodayRounds == 2 && cycleJournal.Read().RoundIds?.Length == 2 && cycle.Growth.Days == 1;
            cycle.Reset(); cycle.StartPomodoro(); cycleTime.Add(TimeSpan.FromMinutes(20)); cycle.Advance(); cycleTime.Add(TimeSpan.FromMinutes(1)); cycle.Reset();
            checks["partial round and reset stop future phases"] = !cycle.Cycling && !cycle.Running && cycle.TodayRounds == 2;
            cycle.StartPomodoro(); cycleTime.Add(TimeSpan.FromHours(5)); cycle.Advance();
            checks["missed phases do not award unattended rounds"] = !cycle.Running && cycle.TodayRounds == 2;
            var sameRound = Guid.NewGuid();
            var roundDate = DateOnly.FromDateTime(cycleTime.GetLocalNow().DateTime);
            var counts = cycleJournal.Complete(roundDate, sameRound).RoundIds!.Length;
            var concurrentWriter = new HackerJournal(Path.Combine(store.DirectoryPath, "cycle-check"));
            concurrentWriter.Complete(roundDate, Guid.NewGuid());
            checks["retry cannot duplicate a saved round even after another writer"] =
                cycleJournal.Complete(roundDate, sameRound).RoundIds!.Length == counts + 1;
            cycleTime.Add(TimeSpan.FromDays(1));
            checks["daily round display rolls over"] = cycle.TodayRounds == 0;
            clockTheme.SelectedIndex = 2; var cycleWindow = panels["clock"]; cycleWindow.UpdateLayout(); Click(startPomo); cycleWindow.UpdateLayout();
            checks["mandala and explicit cycle button work in the clock"] = mandala.IsVisible && !room.IsVisible &&
                clock.ActualHeight == roomHeight && clockDate!.IsVisible &&
                !clockRadar!.IsVisible && rest.Focusing && remaining.Text.Contains("集中") && !startPomo.IsEnabled;
            Capture(cycleWindow, Path.Combine(directory, "clock-pomodoro.png")); Click(resetRest);
            checks["stop returns the ordinary timer"] = !rest.Cycling && startRest.IsEnabled && minuteWheel.IsEnabled;
            string capDir = Path.Combine(store.DirectoryPath, "cap-fixture"); Directory.CreateDirectory(capDir);
            string capFile = Path.Combine(capDir, "growth-v1.json");
            File.WriteAllText(capFile, JsonSerializer.Serialize(new HackerGrowth(364, future)));
            var cap = new HackerJournal(capDir);
            checks["growth stops at 365 days"] = cap.Complete(future.AddDays(1)).Days == 365 && cap.Complete(future.AddDays(2)).Days == 365;
            File.WriteAllText(capFile, "{}");
            try { cap.Complete(future); checks["unreadable progress preserved"] = false; }
            catch (InvalidDataException) { checks["unreadable progress preserved"] = File.ReadAllText(capFile) == "{}"; }
        }
        catch (Exception ex) { error = ex.ToString(); }
        bool passed = error == null && checks.Count > 10 && checks.Values.All(v => v);
        File.WriteAllText(Path.Combine(directory, "clock-checks.json"), JsonSerializer.Serialize(new { passed, checks, error }, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(passed ? 0 : 1);
    }
}
