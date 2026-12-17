using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    internal async Task Check(string directory)
    {
        var results = new Dictionary<string,object>();
        void Assert(string key, bool pass) => results.Add(key,pass);
        void ClickMap(DiskMap map, string name)
        {
            UpdateLayout();
            var glyph = map.Children.OfType<DiskMap.Glyph>().Single(g => g.Item.Name == name);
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
            var normal = new DiskDeckWindow(new Settings(), false, _ => { handoffs++; return Task.FromResult(false); });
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
            }
            finally { normal.Close(); }
            await Load(root);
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
