using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    string[]? fileDeckCheckPaths;

    internal async Task CheckFileDeck(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new Dictionary<string, object>();
        void Check(string name, bool value) => checks[name] = value;
        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (IOException) { return true; }
        }

        try
        {
            foreach (var module in modules.Values.ToArray()) module.Close();
            string root = Directory.CreateDirectory(Path.Combine(Path.GetFullPath(directory), "demo-" + Guid.NewGuid().ToString("N")[..10])).FullName;
            string[] folders = ["Projects", "Archive", "Downloads", "Music"];
            var paths = folders.Select(n => Directory.CreateDirectory(Path.Combine(root, n)).FullName).ToArray();
            string a = paths[0], b = paths[1];
            foreach (string name in new[] { "Assets", "Documents", "FILE DECK", "Screenshots", "サンプル資料" })
                FileDeckIO.NewFolder(a, name);
            foreach (string name in new[] { "2026", "Photos", "Releases", "作業メモ" })
                FileDeckIO.NewFolder(b, name);
            File.WriteAllText(Path.Combine(a, "README.md"), "# FILE DECK\nローカルのサンプル");
            File.WriteAllText(Path.Combine(a, "テーマ設定.json"), "{}");
            File.WriteAllText(Path.Combine(a, "確認リスト.txt"), new string('A', 70000));
            File.WriteAllText(Path.Combine(a, "ファイル一覧.csv"), "id,name\n");
            File.WriteAllText(Path.Combine(a, "Assets", "index.html"), "fixture");
            File.WriteAllText(Path.Combine(b, "作業記録.md"), "sample");
            File.WriteAllText(Path.Combine(b, "catalog.csv"), "id,name\n");
            File.WriteAllText(Path.Combine(paths[2], "リリースノート.md"), "test");
            File.WriteAllText(Path.Combine(paths[3], "Playlist.m3u"), "#EXTM3U");
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(new BitmapImage(new Uri("pack://application:,,,/Assets/NemumaruHacker.png"))));
            using (var stream = File.Create(Path.Combine(a, "Nemumaru.png"))) png.Save(stream);

            fileDeckCheckPaths = paths;
            Check("deck starts closed", fileDeck == null);
            nav["files"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var w = fileDeck ?? throw new InvalidOperationException("Navigation failed to create FILE DECK.");
            Check("navigation opens visible two-pane window", w.IsVisible && w.Count == 2);
            await Task.WhenAll(w.Panes.Select(p => p.Pending));
            nav["files"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("second click reuses the window", fileDeck == w && w.IsVisible && w.Count == 2);
            var left = w.Panes[0]; var right = w.Panes[1];
            Check("initial rows", left.Rows.Items.Count == 10 && right.Rows.Items.Count == 6);
            DeckItem Find(string name) => left.Rows.Items.Cast<DeckItem>().Single(i => i.Name == name);
            left.Rows.SelectedItem = Find("README.md");
            await Task.Delay(180);
            Capture(w, Path.Combine(directory, "file-deck.png"));
            var buttons = Descendants<Button>(w).ToArray();
            Button ActionButton(string text) => buttons.Single(bu => bu.Content?.ToString() == text);
            Check("preview has no launch or mutation", new[] { "F2  名前変更", "F5  コピー", "F6  移動", "F7  新規", "Del  ごみ箱", "EXPLORER", ">_ PS" }
                .All(text => !ActionButton(text).IsEnabled) && !left.Star.IsEnabled);
            Check("read-only preview enabled", ActionButton("F3  表示").IsEnabled);
            var md = Find("README.md"); var image = Find("Nemumaru.png");
            Check("Markdown rendering", await FileDeckPreview.Load(md) is TextBox box && box.IsReadOnly && box.Text.Contains("ローカル"));
            Check("image rendering", await FileDeckPreview.Load(image) is Image { Source: BitmapSource { PixelWidth: > 0 } });
            Check("large text capped", await FileDeckPreview.Load(Find("確認リスト.txt")) is TextBox textBox &&
                textBox.Text.Length < 66000 && textBox.Text.Contains("64K"));
            left.Query.Text = "readME";
            Check("filter isolated", left.Rows.Items.Count == 1 && right.Rows.Items.Count == 6);
            left.Query.Clear(); left.NewTab(); await left.Pending;
            await left.Navigate(Path.Combine(a, "Assets")); left.History(false); await left.Pending;
            Check("history back", left.Folder == a);
            left.History(true); await left.Pending;
            Check("history forward", left.Folder == Path.Combine(a, "Assets"));
            left.RemoveTab(); await left.Pending;
            Check("tab restores folder", left.Folder == a && left.Tabs.Children.Count == 1);
            await left.Navigate(Path.Combine(a, "missing"));
            Check("failed enumeration prevents stale actions", !left.Ready && left.Rows.Items.Count == 0);
            await left.Reload();
            var old = left.Navigate(b); await left.Navigate(a); await old;
            Check("newest navigation wins", left.Ready && left.Folder == a && left.Rows.Items.Count == 10);
            w.SetMode(4); await Task.WhenAll(w.Panes.Select(p => p.Pending));
            w.ActivatePane(w.Panes[2]); w.UpdateLayout(); await Task.Delay(150);
            Check("four visible panes and correct target", w.Panes.All(p => p.IsVisible && p.Rows.ActualHeight > 30) && w.Destination.Id == 'D');
            Capture(w, Path.Combine(directory, "file-deck-four.png"));
            w.Width = w.MinWidth; w.Height = w.MinHeight; w.UpdateLayout(); await Task.Delay(120);
            Check("small layout", w.Panes.All(p => p.Address.ActualWidth >= 80 && p.Rows.ActualHeight >= 50 && p.Rows.Columns[0].ActualWidth >= 54 && p.Rows.Columns[2].ActualWidth >= 76));
            Capture(w, Path.Combine(directory, "file-deck-small.png"));
            w.SetMode(1); w.UpdateLayout();
            Check("single pane prevents transfer to hidden panel", w.Panes.Count(p => p.IsVisible) == 1 && w.Active == w.Destination);
            w.Close();
            Check("closing the deck keeps console alive", fileDeck == null && IsVisible);

            var quick = Descendants<Button>(panels["launcher"]).Single(b => (string)b.Content == "FILE DECK");
            quick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var fromQuick = fileDeck ?? throw new InvalidOperationException("QUICK LAUNCH failed to open FILE DECK");
            Check("Quick Launch opens its own internal deck", fromQuick.IsVisible && quick.ContextMenu == null);
            fromQuick.WindowState = WindowState.Minimized;
            quick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("Quick Launch restores minimized deck", fileDeck == fromQuick && fromQuick.WindowState == WindowState.Normal);
            nav["files"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("navigation and Quick Launch share one deck", fileDeck == fromQuick);
            await Task.WhenAll(fromQuick.Panes.Select(p => p.Pending));
            fromQuick.Close();

            // Exercise the real action availability without launching programs or confirming writes.
            var live = new FileDeckWindow(new Settings(), false, () => { }, paths);
            live.Show();
            await Task.WhenAll(live.Panes.Select(p => p.Pending));
            var liveButtons = Descendants<Button>(live).ToArray();
            var copyButton = liveButtons.Single(bu => bu.Content?.ToString() == "F5  コピー");
            var moveButton = liveButtons.Single(bu => bu.Content?.ToString() == "F6  移動");
            live.Active.Rows.SelectedItem = live.Active.Rows.Items.Cast<DeckItem>().Single(i => i.Name == "README.md");
            live.ToggleFavorite(a);
            await Task.Delay(130);
            Check("native actions target opposite pane", copyButton.IsEnabled && moveButton.IsEnabled && live.Destination.Folder == b);
            Capture(live, Path.Combine(directory, "file-deck-live.png"));
            await live.Destination.Navigate(a);
            Check("same folder disables transfer", !copyButton.IsEnabled && !moveButton.IsEnabled);
            await live.Destination.Navigate(b);
            live.SetMode(1);
            Check("hidden destination disables native transfer", !copyButton.IsEnabled && !moveButton.IsEnabled);
            live.Close();

            DeckItem Item(string dir, string name) => FileDeckIO.Read(dir, default).Single(i => i.Name == name);
            FileDeckIO.Transfer([md, Item(a, "Assets")], b, false);
            Check("copy includes nested files", File.ReadAllText(Path.Combine(b, "Assets", "index.html")) == "fixture" && File.Exists(md.Path));
            File.WriteAllText(Path.Combine(b, "README.md"), "preserve");
            var other = Item(a, "テーマ設定.json");
            Check("collision rejects entire batch", Rejected(() => FileDeckIO.Transfer([other, md], b, true)) &&
                File.ReadAllText(Path.Combine(b, "README.md")) == "preserve" && File.Exists(other.Path));
            Check("self and descendant transfer rejected", Rejected(() => FileDeckIO.Transfer([Item(a, "Assets")], Path.Combine(a, "Assets"), false)));
            FileDeckIO.Transfer([other], b, true);
            FileDeckIO.Rename(Item(b, other.Name), "テスト 01.json");
            Check("move and rename", !File.Exists(other.Path) && File.ReadAllText(Path.Combine(b, "テスト 01.json")) == "{}");
            Check("rename cannot replace", Rejected(() => FileDeckIO.Rename(Item(b, "テスト 01.json"), "README.md")) &&
                File.ReadAllText(Path.Combine(b, "README.md")) == "preserve");
            Check("invalid names", new[] { ".", "..", "a/b", @"..\test", "file:stream", "CON.txt", "aux.", "LPT1", "x " }
                .All(n => Rejected(() => FileDeckIO.NewFolder(a, n))));
            Check("existing folder not merged", Rejected(() => FileDeckIO.NewFolder(a, "Assets")));
            string special = Path.Combine(a, "x & y ' [a]");
            var shell = FileDeckIO.Shell(special);
            Check("shell path is not a command", shell.WorkingDirectory == special && shell.Arguments == "-NoLogo -NoProfile");
            var explorer = FileDeckIO.Explorer(a);
            Check("Explorer receives directory argument only", !explorer.UseShellExecute &&
                Path.GetFileName(explorer.FileName) == "explorer.exe" && explorer.ArgumentList.Count == 1 &&
                explorer.ArgumentList[0] == a + Path.DirectorySeparatorChar);
            string formerFolder = Directory.CreateDirectory(Path.Combine(root, "replaced.txt")).FullName;
            Directory.Move(formerFolder, Path.Combine(root, "old"));
            File.WriteAllText(formerFolder, "no external launch");
            Check("Explorer rejects folder replaced by file", Rejected(() => FileDeckIO.Explorer(formerFolder)));
            // Record the same handoff used by double-click/Enter, without opening any external application.
            var starts = new List<System.Diagnostics.ProcessStartInfo>();
            int prompts = 0;
            bool Cancel(string _) { prompts++; return false; }
            string[] direct = ["写真.jpg", "Photo.JpG", "album.02.webp", "資料.pdf", "notes.txt", "music.flac", "clip.mp4"];
            foreach (string name in direct)
            {
                string file = Path.Combine(root, name);
                File.WriteAllText(file, "viewer fixture");
                FileDeckIO.OpenAssociated(file, Cancel, starts.Add);
            }
            Check("common viewer files skip only the app confirmation", prompts == 0 &&
                starts.Select(s => s.FileName).SequenceEqual(direct.Select(name => Path.Combine(root, name))) &&
                starts.All(s => s.UseShellExecute && s.Arguments.Length == 0 && s.Verb.Length == 0));
            starts.Clear();
            string[] guarded = ["photo.jpg.exe", "view.cmd", "open.ps1", "image.jpg.lnk", "link.url", "other", "unknown.bin"];
            foreach (string name in guarded)
            {
                string file = Path.Combine(root, name);
                File.WriteAllText(file, "inert fixture");
                FileDeckIO.OpenAssociated(file, Cancel, starts.Add);
            }
            Check("cancelled scripts shortcuts and unknown files never launch", prompts == guarded.Length && starts.Count == 0);
            FileDeckIO.OpenAssociated(Path.Combine(root, "unknown.bin"), _ => true, starts.Add);
            Check("confirmed other file hands off once", starts.Count == 1 && starts[0].FileName == Path.Combine(root, "unknown.bin"));
            Check("missing images do not launch", Rejected(() => FileDeckIO.OpenAssociated(Path.Combine(root, "missing.jpg"), Cancel, starts.Add)) &&
                starts.Count == 1 && prompts == guarded.Length);
            var prefs = new SettingsStore(Path.Combine(root, "prefs"));
            Check("favorite round trip", prefs.Save(new Settings { FileFavorites = [a, a, b] }) == null &&
                prefs.Load().FileFavorites.SequenceEqual(new[] { a, b }));
        }
        catch (Exception ex) { checks["exception"] = ex.ToString(); checks["completed"] = false; }
        bool passed = checks.Values.OfType<bool>().All(v => v);
        checks["passed"] = passed;
        File.WriteAllText(Path.Combine(directory, "file-deck-checks.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        Application.Current.Shutdown(passed ? 0 : 1);
    }
}
