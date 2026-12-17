using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    // No Shell calls during checks, even when exercising the affirmative path.
    sealed class TestBin : IDriveRecycleBin
    {
        public BinInfo Contents = new(14, 10_010_000_000, "demo-disk");
        public int Queries, Deletions;
        public string? Target;
        public bool Fail;
        public string VolumeId(string drive) => Contents.VolumeId ?? "demo-disk";
        public BinInfo Query(string drive)
        {
            Queries++;
            if (Fail) throw new IOException();
            return Contents;
        }
        public void EmptyConfirmed(nint owner, string drive, string volumeId)
        {
            if (owner == 0 || volumeId != VolumeId(drive)) throw new InvalidOperationException();
            Deletions++;
            Target = drive;
            Contents = new(0, 0, volumeId);
        }
    }

    async Task CheckDriveTools(TestBin bin, string directory, string root, Action<string, bool> assert)
    {
        if (!ReferenceEquals(bin, recycleBin)) throw new InvalidOperationException("Missing fake bin");
        void Press() => emptyBin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Review(bool approve, bool change = false, bool swapDrive = false)
        {
            bool shown = false, safeDefault = false;
            var op = Dispatcher.InvokeAsync(() =>
            {
                var dialog = OwnedWindows.OfType<RecycleBinDialog>().Single();
                try
                {
                    shown = true;
                    safeDefault = dialog.CancelAction.IsCancel && dialog.CancelAction.IsDefault &&
                                  !dialog.DeleteAction.IsDefault && !emptyBin.IsEnabled;
                    if (change) bin.Contents = new(15, 10_010_000_001, "demo-disk");
                    if (swapDrive) bin.Contents = bin.Contents with { VolumeId = "replacement" };
                    if (!approve) ConsoleWindow.Capture(dialog, Path.Combine(directory, "bin-review.png"));
                    (approve ? dialog.DeleteAction : dialog.CancelAction).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            Press();
            if (!shown) op.Abort();
            if (!shown || !safeDefault || op.Task.IsFaulted)
                throw new InvalidOperationException("Missing safe confirmation", op.Task.Exception);
        }

        assert("x64 Shell query layout", WindowsDriveRecycleBin.ShellLayoutMatchesX64);
        assert("only drive roots", WindowsDriveRecycleBin.IsDriveRoot(@"C:\") &&
            new string?[] { null, "", @"\", "C:", @"C:\folder", @"\\server\share\", @"\\?\C:\", @"1:\" }
                .All(s => !WindowsDriveRecycleBin.IsDriveRoot(s)));
        // Synthetic display for the overflow case. No local filenames appear in the capture.
        var sample = DiskSnapshot.Sample();
        for (int n = 0; n < 32; n++) sample.Root.AddFile($"TRACK-{n+1:00}.wav", 10_000_000);
        sample.Root.Finish();
        snapshot = sample with { Demo = false, ScanVolumeId = "demo-disk" };
        Navigate(snapshot.Root);
        UpdateLayout();
        await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.ApplicationIdle);
        var bar = ConsoleWindow.Descendants<ScrollBar>(listing).Single(b => b.Orientation == Orientation.Vertical && b.IsVisible);
        var viewer = ConsoleWindow.Descendants<ScrollViewer>(listing).First();
        assert("themed commander rail", bar.Maximum > 0 &&
            (bar.Template.FindName("Less", bar) is RepeatButton) == !SystemParameters.HighContrast);
        assert("GCM-90 title", Title.StartsWith("GCM-90", StringComparison.Ordinal));
        ConsoleWindow.Capture(this, Path.Combine(directory, "disk-scroll.png"));
        viewer.ScrollToEnd(); UpdateLayout();
        assert("commander scroll end", viewer.VerticalOffset > 0 && viewer.VerticalOffset == viewer.ScrollableHeight);
        viewer.ScrollToTop(); UpdateLayout();
        assert("commander scroll home", viewer.VerticalOffset == 0);
        ShowSample();
        Press();
        assert("demo suppresses bin", !emptyBin.IsVisible && bin.Queries == 0 && bin.Deletions == 0);
        var scanTask = Load(root);
        Press();
        assert("scan blocks bin", !emptyBin.IsEnabled && bin.Queries == 0);
        await scanTask;
        Width = MinWidth; Height = MinHeight; UpdateLayout();
        ConsoleWindow.Capture(this, Path.Combine(directory, "disk-tools-small.png"));
        assert("drive action fits", emptyBin.IsVisible && emptyBin.IsEnabled && emptyBin.ActualWidth > 40 &&
            emptyBin.TranslatePoint(new Point(), this).X >= 0 &&
            refresh.TranslatePoint(new Point(refresh.ActualWidth, 0), this).X <= ActualWidth);
        Review(false);
        assert("bin cancel", bin.Deletions == 0 && emptyBin.IsEnabled);
        Review(true, true);
        assert("changed bin requires new confirmation", bin.Deletions == 0 && Footer.Foreground == Retro.Amber);
        Review(true, swapDrive: true);
        assert("replacement drive with identical totals cancels empty", bin.Deletions == 0 && Footer.Foreground == Retro.Amber);
        int beforeSwap = bin.Queries;
        Press();
        assert("drive swap after scan blocked before query", bin.Queries == beforeSwap && bin.Deletions == 0 &&
            Footer.Foreground == Retro.Amber);
        bin.Contents = bin.Contents with { VolumeId = "demo-disk" };
        bin.Fail = true; Press(); bin.Fail = false;
        assert("bin query failure", bin.Deletions == 0 && Footer.Foreground == Retro.Amber && emptyBin.IsEnabled);
        var old = snapshot;
        Review(true);
        await PendingScan;
        assert("confirmed drive only and refreshed", bin.Deletions == 1 && bin.Target == Path.GetPathRoot(root) &&
            !ReferenceEquals(snapshot, old) && snapshot?.Root.Name == root);
        Press();
        assert("already empty", bin.Deletions == 1 && Footer.Foreground == Retro.Green && emptyBin.IsEnabled);
    }

    internal async Task Check(string directory)
    {
        var results = new Dictionary<string,object>();
        void Assert(string key, bool pass) => results.Add(key,pass);
        void ClickMap(DiskMap map, string name, string? full = null)
        {
            map.UpdateLayout();
            var glyph = map.Children.OfType<DiskMap.Glyph>().Single(g =>
                g.Item.Name == name && (full == null || g.Item.FullPath == full));
            if (map.InputHitTest(glyph.Probe) != glyph)
                throw new Exception("Hit target mismatch for " + name + " on " + (map == city ? "city" : "radar"));
            glyph.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.MouseDownEvent, Source = glyph });
            UpdateLayout();
        }
        void Command(string name)
        {
            var row = tree.Children.OfType<Button>().Single(b => ((DiskItem)b.Tag).Name == name);
            row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UpdateLayout();
        }
        bool Synced(string full, string firstChild) =>
            path.Text == full && address.Text == full && listing.Items[0] is DiskItem file && file.Name == firstChild &&
            city.Children.OfType<DiskMap.Glyph>().Single(g=>g.Selected).Item.FullPath == full &&
            radar.Children.OfType<DiskMap.Glyph>().Single(g=>g.Selected).Item.FullPath == full &&
            tree.Children.OfType<Button>().Single(b=>b.Background == Retro.Cyan).Tag is DiskItem node && node.FullPath == full;
        try
        {
            Directory.CreateDirectory(directory);
            await Task.Delay(120);
            ConsoleWindow.Capture(this, Path.Combine(directory,"disk-deck.png"));
            Assert("initial demo", Synced(@"D:\Games","RPG") && amount.Text == "144 GB");
            var towers = city.Children.OfType<DiskMap.Glyph>().ToArray();
            var arcs = radar.Children.OfType<DiskMap.Glyph>().ToArray();
            Assert("24 distinct tower and segment targets", towers.Length == 24 && arcs.Length == 24 &&
                towers.Select(t => t.Item).Distinct().Count() == 24 &&
                towers.All(t => city.InputHitTest(t.Probe) == t && arcs.Any(a => a.Item == t.Item)) &&
                arcs.All(a => radar.InputHitTest(a.Probe) == a));
            var heights = towers.OrderByDescending(t => t.Item.Bytes).Select(t => t.TowerHeight).ToArray();
            Assert("larger folders never have shorter towers", heights[0] > heights[^1] &&
                heights.SequenceEqual(heights.OrderDescending()));
            var rpg = towers.Single(t => t.Item.Name == "RPG");
            var sector = arcs.Single(a => a.Item == rpg.Item);
            rpg.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });
            UpdateLayout();
            var marker = (FrameworkElement)radar.Children[radar.Children.Count-1];
            Assert("hover rank size share and cross highlight", scope.Text.Contains("#01") && scope.Text.Contains("82 GB")
                && scope.Text.Contains(DiskMap.Share(82,144)) && scope.Text.Contains(@"D:\Games\RPG")
                && marker.IsVisible && !marker.IsHitTestVisible && radar.InputHitTest(sector.Probe) == sector
                && (marker.TranslatePoint(new Point(marker.Width/2,marker.Height/2),radar)-sector.Probe).Length < 1
                && Synced(@"D:\Games","RPG"));
            ConsoleWindow.Capture(this,Path.Combine(directory,"disk-focus.png"));
            rpg.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
            bool initialMotion = motion;
            void ToggleFx() => effects.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!motion) ToggleFx();
            var lights = city.Children.OfType<Canvas>().Single();
            var sweep = radar.Children.OfType<Canvas>().Single();
            var angle = (System.Windows.Media.RotateTransform)sweep.RenderTransform;
            double beforeAngle = angle.Angle, beforeLight = lights.Opacity;
            await Task.Delay(480);
            Assert("motion runs outside hit areas", city.Moving && radar.Moving &&
                !lights.IsHitTestVisible && !sweep.IsHitTestVisible && beforeAngle != angle.Angle && beforeLight != lights.Opacity);
            ConsoleWindow.Capture(this,Path.Combine(directory,"disk-motion.png"));
            ToggleFx();
            Assert("motion toggle stops both maps", !city.Moving && !radar.Moving && !sweep.IsVisible);
            if (initialMotion) ToggleFx();
            ClickMap(city,"RPG");
            Assert("satellite tower opens subfolder", Synced(@"D:\Games\RPG","RPG.bin") && amount.Text == "82 GB");
            GoBack();
            ClickMap(radar,"Capture");
            Assert("outer segment opens subfolder", Synced(@"D:\Videos\Capture","Capture.bin") && amount.Text == "53 GB");
            GoBack();
            foreach (var (name, first) in new[]{("Videos","Capture"),("Projects","Source"),("Documents","PDF"),("Downloads","Archives"),("Cache","VideoEdit"),("Games","RPG")})
            {
                ClickMap(city,name); Assert("city "+name,Synced(@"D:\"+name,first));
            }
            Command("Videos"); Assert("DOS to city and radar",Synced(@"D:\Videos","Capture"));
            ClickMap(radar,"Projects"); Assert("radar to DOS and city",Synced(@"D:\Projects","Source"));
            ConsoleWindow.Capture(this,Path.Combine(directory,"disk-projects.png"));
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert("back",Synced(@"D:\Videos","Capture"));
            up.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert("up",path.Text==@"D:\" && listing.Items.Count==6 && !up.IsEnabled);
            Width = MinWidth; Height = MinHeight; UpdateLayout();
            ClickMap(city,"Projects");
            Assert("minimum size", Synced(@"D:\Projects","Source") && listing.ActualHeight > 30);
            ConsoleWindow.Capture(this,Path.Combine(directory,"disk-small.png"));
            string root = Directory.CreateDirectory(Path.Combine(Path.GetFullPath(directory),"map-"+Guid.NewGuid().ToString("N"))).FullName;
            string left = Directory.CreateDirectory(Path.Combine(root,"A","same")).FullName;
            string right = Directory.CreateDirectory(Path.Combine(root,"B","same")).FullName;
            File.WriteAllBytes(Path.Combine(left,"left.dat"),new byte[1536]);
            File.WriteAllBytes(Path.Combine(right,"right.dat"),new byte[768]);
            for(int n=0;n<5;n++) Directory.CreateDirectory(Path.Combine(root,"empty-"+n));
            int handoffs = 0;
            var bin = new TestBin();
            string? destination = null;
            var normal = new DiskDeckWindow(new Settings(), false, folder =>
                { destination = folder; handoffs++; return Task.FromResult(false); }, bin);
            try
            {
                normal.Show(); normal.UpdateLayout();
                normal.GoUp();
                Assert("normal launch waits for a folder", normal.welcome.IsVisible && normal.snapshot == null &&
                    normal.request == null && !normal.reveal.IsEnabled && !normal.main.IsVisible);
                ConsoleWindow.Capture(normal,Path.Combine(directory,"disk-start.png"));
                normal.ShowSample();
                await normal.Reveal();
                Assert("demo cannot open a sample path",handoffs == 0 && !normal.reveal.IsEnabled);
                normal.Analyze(root);
                await normal.PendingScan;
                await normal.Reveal();
                Assert("busy handoff preserves scan",handoffs == 1 && normal.Footer.Foreground == Retro.Amber &&
                    normal.snapshot?.Root.Name == root && normal.reveal.IsEnabled);
                Assert("invalid handoff excluded",!DiskSnapshot.CanOpen(Path.Combine(root,"missing")));
                normal.UpdateLayout();
                ClickMap(normal.city,"A");
                Assert("double click on blank space ignores earlier pick", !normal.CompleteMapClick(1) &&
                    !normal.CompleteMapClick(2) && handoffs == 1);
                Assert("first map press reaches segment", !normal.CompleteMapClick(1));
                ClickMap(normal.radar,"same",right);
                Assert("outer double click consumed once", normal.CompleteMapClick(2) && !normal.CompleteMapClick(2));
                await normal.PendingReveal;
                Assert("outer segment handoff uses correct duplicate", destination == right && handoffs == 2);
                normal.GoBack(); normal.UpdateLayout();
                normal.CompleteMapClick(1);
                ClickMap(normal.city,"same",left);
                Assert("tower double click consumed",normal.CompleteMapClick(2));
                await normal.PendingReveal;
                Assert("tower handoff uses correct duplicate", destination == left && handoffs == 3);
                await normal.CheckDriveTools(bin, directory, root, Assert);
            }
            finally { normal.Close(); }
            await Load(root);
            Assert("preview cannot empty bin", recycleBin == null && !emptyBin.IsVisible && !emptyBin.IsEnabled);
            Assert("real folder totals",snapshot?.Root.Bytes==2304 && snapshot.Root.Files==2 && next.IsEnabled);
            ClickMap(city,"A");
            listing.SelectedIndex=0;
            listing.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),Environment.TickCount,System.Windows.Input.Key.Enter)
                { RoutedEvent=Keyboard.PreviewKeyDownEvent });
            Assert("same leaf A",Synced(left,"left.dat"));
            GoUp(); ClickMap(city,"B");
            listing.SelectedIndex=0;
            listing.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),Environment.TickCount,System.Windows.Input.Key.Enter)
                { RoutedEvent=Keyboard.PreviewKeyDownEvent });
            Assert("same leaf B",Synced(right,"right.dat"));
            GoUp(); next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert("beyond six",path.Text==Path.Combine(root,"empty-4") && listing.Items.Count==0 && previous.IsEnabled);
            Assert("rank across pages and empty folder",current.Rank == 7 && selectedName.Text.StartsWith("#07") &&
                !radar.Moving && city.Children.OfType<DiskMap.Glyph>().Single().Item == current);
            var limited = DiskSnapshot.Read(root,CancellationToken.None,2);
            Assert("bounded scan", limited.Limited);
            var cts = new CancellationTokenSource(); cts.Cancel();
            try { DiskSnapshot.Read(root,cts.Token); Assert("cancel",false); }
            catch (OperationCanceledException) { Assert("cancel",true); }
            var before = current.FullPath;
            await Load(Path.Combine(root,"missing"));
            Assert("failed load preserves previous snapshot",path.Text==before && Footer.Foreground==Retro.Amber);
            var stale = Load(root); ShowSample(); await stale;
            Assert("stale result ignored",Synced(@"D:\Games","RPG"));
        }
        catch(Exception ex) { results["exception"]=ex.ToString(); results["completed"]=false; }
        bool pass = results.Values.OfType<bool>().All(x=>x);
        results["passed"]=pass;
        File.WriteAllText(Path.Combine(directory,"disk-deck-checks.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions {WriteIndented=true}));
        Application.Current.Shutdown(pass ? 0 : 1);
    }
}
