using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using K = System.Windows.Input.Key;
using System.Windows.Threading;
using System.Windows.Media.Imaging;

namespace TokuControl;

internal static partial class FileDeckPreview
{
    // Test the managed/native contract against the same two-page local fixture as the UI.
    internal static void CheckPreviewBounds(string path, Action<string, bool> check)
    {
        const int edge = 64, capacity = edge * edge * 4;
        var buffer = new byte[capacity + 16];
        bool Rejected(uint page, uint requestedEdge, int bytes)
        {
            Array.Fill(buffer, (byte)0xA5);
            int hr = RenderDeckPage(path, page, requestedEdge, buffer, bytes, out int w, out int h, out uint count);
            return hr == unchecked((int)0x80070057) && w == 0 && h == 0 && count == 0 &&
                buffer.All(value => value == 0xA5);
        }
        check("PDF rejects short capacity without writing", Rejected(0, edge, capacity - 1));
        check("PDF rejects invalid edges without writing", Rejected(0, 0, capacity) && Rejected(0, PdfEdge + 1, capacity));
        check("PDF rejects out-of-range page without writing", Rejected(2, edge, capacity));
        int result = RenderDeckPage(path, 0, edge, buffer, capacity, out int width, out int height, out uint pages);
        check("PDF exact capacity preserves tail", result == 0 && pages == 2 && width == 48 && height == edge &&
            buffer.Take(width * height * 4).Any(value => value != 0xA5) &&
            buffer.Skip(width * height * 4).All(value => value == 0xA5));

        CheckAutomaticPdfSize(AutomaticPdfLimit);
        bool deferred = false;
        try { CheckAutomaticPdfSize(AutomaticPdfLimit + 1); }
        catch (IOException) { deferred = true; }
        check("large PDFs require explicit preview", deferred);
        bool localOnly = false;
        try { CheckAutomaticPath(@"\\localhost\preview-test\sample.pdf", true); }
        catch (IOException ex) { localOnly = ex.Message.Contains("F3", StringComparison.Ordinal); }
        check("shared paths require explicit preview", localOnly);
    }
}

public sealed partial class ConsoleWindow
{
    string[]? fileDeckCheckPaths;

    // Two genuine PDF pages with different sizes. No external files or PDF generator.
    static void WriteDeckPdf(string file)
    {
        string Page(int h, int stream) => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 360 {h}] /Resources << /Font << /F1 7 0 R >> >> /Contents {stream} 0 R >>";
        string Stream(string content) => $"<< /Length {content.Length} >>\nstream\n{content}\nendstream";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            Page(480, 5), Page(240, 6),
            Stream("0.04 0.1 0.22 rg 0 350 360 130 re f 0.15 0.95 0.72 rg 24 373 50 3 re f BT /F1 10 Tf 24 452 Td (TOKUMARU LABS     /     FILE DECK) Tj 0 -52 Td 1 1 1 rg /F1 25 Tf (Preview guide) Tj ET " +
                "0.04 0.1 0.22 rg BT /F1 17 Tf 24 307 Td (01   Select a file) Tj 0 -24 Td /F1 11 Tf (The preview follows the active pane.) Tj 0 -59 Td /F1 17 Tf (02   Read a PDF) Tj 0 -24 Td /F1 11 Tf (Turn pages and zoom in without leaving the list.) Tj 0 -59 Td /F1 17 Tf (03   Take a closer look) Tj 0 -24 Td /F1 11 Tf (Press Space or F3 for the larger viewer.) Tj 0 -75 Td /F1 9 Tf (QUICK START     /     01) Tj ET"),
            Stream("BT /F1 18 Tf 24 140 Td (Page 2   /   Landscape) Tj ET"),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        ];
        var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        foreach (string obj in objects)
        {
            offsets.Add(pdf.Length); pdf.Append($"{offsets.Count} 0 obj\n{obj}\nendobj\n");
        }
        int start = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        File.WriteAllText(file, pdf.ToString(), System.Text.Encoding.ASCII);
    }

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
            File.WriteAllText(Path.Combine(a, "README.md"), "# FILE DECK\nローカルのサンプル\n\n## 操作ガイド\n- **Space**　拡大表示\n- **Esc**　閉じる\n- **Tab**　ペイン切替\n\n> 選択したファイルの内容がここに表示されます。");
            File.WriteAllText(Path.Combine(a, "テーマ設定.json"), "{}");
            File.WriteAllText(Path.Combine(a, "確認リスト.txt"), new string('A', 70000));
            File.WriteAllText(Path.Combine(a, "ファイル一覧.csv"), "id,name\n");
            File.WriteAllText(Path.Combine(a, "Assets", "index.html"), "fixture");
            File.WriteAllText(Path.Combine(b, "作業記録.md"), "sample");
            File.WriteAllText(Path.Combine(b, "catalog.csv"), "id,name\n");
            File.WriteAllText(Path.Combine(paths[2], "リリースノート.md"), "test");
            WriteDeckPdf(Path.Combine(b, "Quick Start.pdf"));
            await Task.Run(() => FileDeckPreview.CheckPreviewBounds(Path.Combine(b, "Quick Start.pdf"), Check));
            File.WriteAllText(Path.Combine(b, "invalid.pdf"), "not a PDF");
            File.WriteAllText(Path.Combine(b, "unknown.bin"), "inert");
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
            Check("initial rows", left.Rows.Items.Count == 10 && right.Rows.Items.Count == 9);
            DeckItem Find(string name) => left.Rows.Items.Cast<DeckItem>().Single(i => i.Name == name);
            left.Rows.SelectedItem = Find("README.md");
            await w.Side.Pending; await Task.Delay(100);
            Capture(w, Path.Combine(directory, "file-deck.png"));
            var buttons = Descendants<Button>(w).ToArray();
            Button ActionButton(string text) => buttons.Single(bu => bu.Content?.ToString() == text);
            Check("preview has no launch or mutation", new[] { "F2  名前変更", "F5  コピー", "F6  移動", "F7  新規", "Del  ごみ箱", "EXPLORER", ">_ PS" }
                .All(text => !ActionButton(text).IsEnabled) && !left.Star.IsEnabled);
            Check("read-only preview enabled", ActionButton("F3  表示").IsEnabled);
            var md = Find("README.md"); var image = Find("Nemumaru.png");
            Check("default preview and Markdown rendering", w.Side.IsVisible && w.Side.ContentView is RichTextBox box &&
                box.IsReadOnly && box.Document.Blocks.FirstBlock is System.Windows.Documents.Paragraph { FontSize: 22 } &&
                new System.Windows.Documents.TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text.Contains("ローカル"));
            left.Rows.SelectedItem = image;
            await w.Side.Pending;
            Check("image rendering", w.Side.ContentView is ScrollViewer { Content: Image { Source: BitmapSource { PixelWidth: > 0 } } });
            left.Rows.SelectedItem = Find("確認リスト.txt"); await w.Side.Pending;
            Check("large text capped", w.Side.ContentView is TextBox textBox &&
                textBox.Text.Length < 66000 && textBox.Text.Contains("64K"));
            DeckItem Right(string name) => right.Rows.Items.Cast<DeckItem>().Single(i => i.Name == name);
            var pdf = Right("Quick Start.pdf");
            right.Rows.SelectedItem = pdf;
            Check("inactive pane does not change preview", w.Side.Item == Find("確認リスト.txt"));
            w.ActivatePane(right); await w.Side.Pending; w.UpdateLayout(); await Task.Delay(100);
            Image? Sheet() => (w.Side.ContentView as ScrollViewer)?.Content as Image;
            if (Sheet() == null) throw new IOException("PDF: " + (w.Side.ContentView as TextBlock)?.Text);
            Check("PDF preview is portrait", Sheet()!.Height > Sheet()!.Width && Sheet()!.Width > 100);
            var bitmap = (BitmapSource)Sheet()!.Source;
            int Pixel(int y)
            {
                int[] sample = new int[1];
                bitmap.CopyPixels(new Int32Rect(bitmap.PixelWidth / 2, y, 1, 1), sample, 4, 0);
                return sample[0] & 0xffffff;
            }
            Check("PDF contains the dark header and white page", Pixel(10) < 0x303060 && Pixel(bitmap.PixelHeight - 10) == 0xffffff);
            Capture(w, Path.Combine(directory, "file-deck-pdf.png"));
            var width = Sheet()!.Width;
            w.Side.Resize(2);
            Check("zoom", Sheet()!.Width > width);
            w.Side.Resize(0);
            w.Side.Move(1); await w.Side.Pending; w.UpdateLayout();
            Check("second page landscape", w.Side.Index == 1 && Sheet()!.Width > Sheet()!.Height);
            w.Side.Move(1);
            Check("last page clamp", w.Side.Index == 1);
            void Press(UIElement target, Key key)
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                target.RaiseEvent(e);
            }
            async Task CheckPopup(Key key)
            {
                bool opened = false, closed = false;
                Exception? failure = null;
                var check = Dispatcher.InvokeAsync(async () =>
                {
                    var dialog = w.OwnedWindows.OfType<RetroWindow>().FirstOrDefault(d => d.Key == "view");
                    if (dialog == null) return;
                    try
                    {
                        var large = dialog.Layout.Children.OfType<DeckPreviewPane>().Single();
                        await large.Pending;
                        opened = large.Index == 1 && large.ContentView is ScrollViewer;
                        Press(dialog, K.Left); await large.Pending; dialog.UpdateLayout();
                        Check(key + " page navigation", large.Index == 0 && large.ContentView is ScrollViewer);
                        if (key == K.F3) Capture(dialog, Path.Combine(directory, "file-deck-large.png"));
                        Press(dialog, K.Escape);
                        closed = !dialog.IsVisible;
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { if (dialog.IsVisible) dialog.Close(); }
                }, DispatcherPriority.ApplicationIdle);
                Press(right.Rows, key);
                await check.Task.Unwrap();
                if (failure != null) throw failure;
                Check(key + " opens current page and Esc closes", opened && closed && w.Side.Index == 1);
            }
            right.Rows.Focus();
            await CheckPopup(K.F3);
            await CheckPopup(K.Space);
            w.Side.Move(-1); await w.Side.Pending;
            Check("first page restored", w.Side.Index == 0 && Sheet()!.Height > Sheet()!.Width);
            using (File.Open(pdf.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Check("PDF released after rendering", true);
            File.Move(pdf.Path, pdf.Path + ".held");
            w.Side.Move(1); await w.Side.Pending;
            Check("failed next page keeps the old page", w.Side.Index == 0 && Sheet() != null);
            File.Move(pdf.Path + ".held", pdf.Path);
            right.Rows.SelectedItem = Right("invalid.pdf"); await w.Side.Pending;
            Check("malformed PDF handled inline", w.Side.ContentView is TextBlock { Foreground: var brush } && brush == Retro.Amber);
            right.Rows.SelectedItem = Right("unknown.bin");
            Check("unsupported stays inert", w.Side.ContentView is TextBlock && w.Side.Pending.IsCompleted);
            right.Rows.SelectedItem = pdf;
            var oldRead = w.Side.Pending;
            w.ActivatePane(left); left.Rows.SelectedItem = md;
            await Task.WhenAll(oldRead, w.Side.Pending);
            Check("latest selection wins", w.Side.Item == md && w.Side.ContentView is RichTextBox);
            left.Rows.SelectedItems.Add(image);
            Check("multiple selection clears preview", w.Side.Item == null && w.Side.ContentView is TextBlock);
            left.Rows.UnselectAll(); left.Rows.SelectedItem = image;
            w.TogglePreview(); w.UpdateLayout();
            Check("hiding the preview releases the width", !w.Side.IsVisible && w.Side.ContentView == null && left.ActualWidth > 500);
            w.TogglePreview(); await w.Side.Pending; w.UpdateLayout();
            Check("showing reloads selection", w.Side.IsVisible && Sheet() != null);
            left.Rows.SelectedItem = Find("Assets");
            Check("folder clears preview", w.Side.ContentView is TextBlock);
            left.Query.Text = "readME";
            Check("filter isolated", left.Rows.Items.Count == 1 && right.Rows.Items.Count == 9);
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
            left.Rows.SelectedItem = left.Rows.Items.Cast<DeckItem>().Single(i => i.Name == "README.md");
            await w.Side.Pending;
            Check("preview in single pane", w.Side.IsVisible && w.Side.ContentView is RichTextBox);
            Check("single pane prevents transfer to hidden panel", w.Panes.Count(p => p.IsVisible) == 1 && w.Active == w.Destination);
            w.TogglePreview();
            w.Close();
            Check("closing the deck keeps console alive", fileDeck == null && IsVisible);

            var quick = Descendants<Button>(panels["launcher"]).Single(b => (string)b.Content == "FILE DECK");
            quick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var fromQuick = fileDeck ?? throw new InvalidOperationException("QUICK LAUNCH failed to open FILE DECK");
            Check("Quick Launch opens its own internal deck", fromQuick.IsVisible && fromQuick.Side.IsVisible && quick.ContextMenu == null);
            fromQuick.WindowState = WindowState.Minimized;
            quick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("Quick Launch restores minimized deck", fileDeck == fromQuick && fromQuick.WindowState == WindowState.Normal);
            nav["files"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("navigation and Quick Launch share one deck", fileDeck == fromQuick);
            await Task.WhenAll(fromQuick.Panes.Select(p => p.Pending));
            nav["disk"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var initialMap = diskDeck ?? throw new InvalidOperationException("Missing DISK DECK");
            initialMap.UpdateLayout();
            Button MapButton(DiskDeckWindow window) => Descendants<Button>(window).Single(b => b.Content as string == "FILE DECK");
            Check("demo has no handoff to real files", !MapButton(initialMap).IsEnabled);
            initialMap.WindowState = WindowState.Minimized;
            var diskQuick = Descendants<Button>(panels["launcher"]).Single(b => b.Content as string == "DISK DECK");
            diskQuick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("Quick Launch restores original disk map", diskDeck == initialMap && initialMap.WindowState == WindowState.Normal);
            initialMap.WindowState = WindowState.Minimized;
            diskGraph.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseDownEvent, Source = diskGraph });
            Check("SYSTEM PULSE restores original disk map", diskDeck == initialMap && initialMap.WindowState == WindowState.Normal);
            Descendants<Button>(fromQuick).Single(b => b.Content as string == "DISK DECK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check("FILE DECK reuses disk map", diskDeck == initialMap && !MapButton(initialMap).IsEnabled);
            initialMap.Close();
            Check("disk map closes independently", diskDeck == null && fileDeck == fromQuick && fromQuick.IsVisible);

            // Exercise the real action availability without launching programs or confirming writes.
            // Keep malformed and unsupported test inputs out of the sample screenshot.
            File.Move(Path.Combine(b, "invalid.pdf"), Path.Combine(root, "invalid.pdf"));
            File.Move(Path.Combine(b, "unknown.bin"), Path.Combine(root, "test-data.bin"));
            var live = new FileDeckWindow(new Settings(), false, () => { }, OpenDiskDeck, paths);
            live.Show();
            await Task.WhenAll(live.Panes.Select(p => p.Pending));
            var liveButtons = Descendants<Button>(live).ToArray();
            var diskButton = liveButtons.Single(bu => bu.Content?.ToString() == "DISK DECK");
            diskButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var map = diskDeck ?? throw new InvalidOperationException("Missing active directory map");
            await map.PendingScan;
            map.UseStreet(false);
            map.UpdateLayout();
            Check("DISK DECK opens active directory", diskButton.IsEnabled &&
                Descendants<TextBox>(map).Any(t => t.IsReadOnly && t.Text == a) &&
                Descendants<DiskMap>(map).Count(m => m.Children.OfType<DiskMap.Glyph>().Any(g => g.Item.Parent?.Name == a)) == 2);
            var city = Descendants<DiskMap>(map).Single(m => m.Width > 500);
            var building = city.Children.OfType<DiskMap.Glyph>().Single(g => g.Item.Name == "Assets");
            Check("real city hit", city.InputHitTest(building.Probe) == building);
            building.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseDownEvent, Source = building });
            map.UpdateLayout();
            fromQuick.TogglePreview();
            MapButton(map).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await map.PendingReveal;
            Check("city selection opens original FILE DECK with preview", MapButton(map).IsEnabled &&
                fileDeck == fromQuick && fromQuick.Active.Folder == Path.Combine(a,"Assets") &&
                fromQuick.Active.Ready && fromQuick.Side.IsVisible && fromQuick.Active.Rows.Items.Cast<DeckItem>().Any(i => i.Name == "index.html"));
            fromQuick.Close();
            Check("closing FILE DECK keeps disk map open", diskDeck == map && map.IsVisible);
            map.Close();
            var copyButton = liveButtons.Single(bu => bu.Content?.ToString() == "F5  コピー");
            var moveButton = liveButtons.Single(bu => bu.Content?.ToString() == "F6  移動");
            live.Active.Rows.SelectedItem = live.Active.Rows.Items.Cast<DeckItem>().Single(i => i.Name == "README.md");
            live.ToggleFavorite(a);
            await live.Side.Pending; await Task.Delay(100);
            Check("native actions target opposite pane", copyButton.IsEnabled && moveButton.IsEnabled && live.Destination.Folder == b);
            Capture(live, Path.Combine(directory, "file-deck-live.png"));
            var archive = live.Destination;
            live.ActivatePane(archive);
            archive.Rows.SelectedItem = archive.Rows.Items.Cast<DeckItem>().Single(i => i.Name == pdf.Name);
            await live.Side.Pending; live.UpdateLayout(); await Task.Delay(80);
            Capture(live, Path.Combine(directory, "file-deck-guide.png"));
            live.ActivatePane(live.Panes[0]);
            await live.Destination.Navigate(a);
            Check("same folder disables transfer", !copyButton.IsEnabled && !moveButton.IsEnabled);
            await live.Destination.Navigate(b);
            await CheckDragAndConflicts(live, copyButton, moveButton, root, directory, Check);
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

    async Task CheckDragAndConflicts(FileDeckWindow live, Button copy, Button move, string root, string output, Action<string, bool> check)
    {
        string from = Directory.CreateDirectory(Path.Combine(root, "Inbox")).FullName;
        string to = Directory.CreateDirectory(Path.Combine(root, "Saved")).FullName;
        string Source(string name) => Path.Combine(from, name);
        string Target(string name) => Path.Combine(to, name);
        foreach (string name in new[] { "11_1.txt", "11_2.txt", "11_3.txt" })
        {
            File.WriteAllText(Source(name), "source " + name);
            File.WriteAllText(Target(name), "existing " + name);
        }
        var pane = live.Active;
        await Task.WhenAll(pane.Navigate(from), live.Destination.Navigate(to));
        live.UpdateLayout();
        var rows = pane.Rows;
        Point Row(int index) => ((DataGridRow)rows.ItemContainerGenerator.ContainerFromIndex(index))
            .TranslatePoint(new Point(95, 10), rows);
        var blank = new Point(260, rows.ActualHeight - 50);
        bool below = pane.BeginDrag(blank);
        pane.ExtendDrag(Row(1));
        check("drag from blank space selects the last two rows", below &&
            pane.Selection.Select(i => i.Name).ToHashSet().SetEquals(["11_2.txt", "11_3.txt"]) &&
            pane.SelectionBand.IsVisible && live.Side.Item == null && copy.IsEnabled && move.IsEnabled);
        // Use synthetic display paths for the public examples. Transfers stay in the test directory.
        pane.Address.Text = @"C:\Demo\Inbox";
        live.Destination.Address.Text = @"C:\Demo\Saved";
        Capture(live, Path.Combine(output, "file-deck-drag.png"));
        pane.Address.Text = from;
        live.Destination.Address.Text = to;
        pane.EndDrag();
        check("release retains selection and action buttons", pane.Selection.Length == 2 &&
            !pane.SelectionSurface.IsMouseCaptured && !pane.SelectionBand.IsVisible && copy.IsEnabled && move.IsEnabled);
        pane.BeginDrag(Row(0));
        pane.ExtendDrag(Row(2));
        check("row drag selects full range", pane.Selection.Length == 3);
        pane.ExtendDrag(Row(1));
        pane.EndDrag();
        check("drag reversal shrinks the range", pane.Selection.Select(i => i.Name).ToHashSet().SetEquals(["11_1.txt", "11_2.txt"]));
        var pair = pane.Selection.OrderBy(i => i.Name).ToArray();
        Exception? dialogError = null;
        int prompts = 0;
        ConflictDecision? Resolve(TransferConflict conflict)
        {
            prompts++;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var dialog = live.OwnedWindows.OfType<RetroWindow>().Single(w => w.Key == "conflict");
                try
                {
                    var all = Descendants<CheckBox>(dialog).Single();
                    var field = Descendants<TextBox>(dialog).Single();
                    check("editable suggestion keeps extension outside selection", field.Text == "11_1 (2).txt" && field.SelectedText == "11_1 (2)");
                    all.IsChecked = true;
                    Capture(dialog, Path.Combine(output, "file-deck-conflict.png"));
                    Descendants<Button>(dialog).Single(b => b.Content as string == "別名で保存").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception ex) { dialogError = ex; }
                finally { if (dialog.IsVisible) dialog.Close(); }
            });
            return live.AskConflict(conflict, @"C:\Demo\Saved", false);
        }
        var result = await Task.Run(() => FileDeckIO.Transfer(pair, to, false, c => Dispatcher.Invoke(() => Resolve(c))));
        if (dialogError != null) throw dialogError;
        check("save as applies fresh numbers to remaining conflicts", prompts == 1 && result == new TransferResult(2, 0, 2) &&
            File.ReadAllText(Target("11_1 (2).txt")) == "source 11_1.txt" && File.ReadAllText(Target("11_2 (2).txt")) == "source 11_2.txt" &&
            File.ReadAllText(Target("11_1.txt")) == "existing 11_1.txt" && pair.All(i => File.Exists(i.Path)));

        DeckItem Item(string name) => FileDeckIO.Read(from, default).Single(i => i.Name == name);
        File.WriteAllText(Source("free.txt"), "free");
        var free = Item("free.txt");
        result = FileDeckIO.Transfer([free, .. pair], to, true, c => c.Number == 1 ? new(c.Suggestion) : null);
        check("late cancel writes nothing", result == null && File.Exists(free.Path) && !File.Exists(Target("free.txt")) &&
            !File.Exists(Target("11_1 (3).txt")) && pair.All(i => File.Exists(i.Path)));
        prompts = 0;
        result = FileDeckIO.Transfer([free, .. pair], to, true, c => { prompts++; return new(null, true); });
        check("skip all moves only nonconflicting files", prompts == 1 && result == new TransferResult(1, 2, 0) &&
            !File.Exists(free.Path) && File.ReadAllText(Target("free.txt")) == "free" && pair.All(i => File.Exists(i.Path)));
        File.WriteAllText(Source("11_1 (3).txt"), "reserved");
        result = FileDeckIO.Transfer([pair[0], Item("11_1 (3).txt")], to, false, c => new(c.Suggestion));
        check("generated names avoid disk and batch collisions", result == new TransferResult(2, 0, 1) &&
            File.ReadAllText(Target("11_1 (3).txt")) == "reserved" && File.ReadAllText(Target("11_1 (4).txt")) == "source 11_1.txt");
        prompts = 0;
        result = FileDeckIO.Transfer(pair, to, true, c => ++prompts switch
        {
            1 => new("../bad.txt"), 2 => new("11_3.txt"), 3 when c.Problem != null => new("別名.txt"), _ => new(null)
        });
        check("custom move rejects invalid or occupied names then skips next", prompts == 4 &&
            result == new TransferResult(1, 1, 1) && !File.Exists(pair[0].Path) && File.Exists(pair[1].Path) &&
            File.ReadAllText(Target("別名.txt")) == "source 11_1.txt" && File.ReadAllText(Target("11_3.txt")) == "existing 11_3.txt");
        File.WriteAllText(Source("late.txt"), "original");
        check("target appearing during prompt prevents the batch", RejectedLateTarget());
        Directory.CreateDirectory(Source("notes.v1"));
        File.WriteAllText(Source("notes.v1/todo.txt"), "todo");
        File.WriteAllText(Target("notes.v1"), "keep file");
        File.WriteAllText(Source(".env"), "test");
        Directory.CreateDirectory(Target(".env"));
        result = FileDeckIO.Transfer([Item("notes.v1"), Item(".env")], to, false, c => new(c.Suggestion, true));
        check("folder and extensionless file conflicts keep both kinds intact", result == new TransferResult(2, 0, 2) &&
            File.ReadAllText(Target("notes.v1 (2)/todo.txt")) == "todo" && File.ReadAllText(Target("notes.v1")) == "keep file" &&
            Directory.Exists(Target(".env")) && File.ReadAllText(Target(".env (2)")) == "test");

        for (int n = 0; n < 60; n++) File.WriteAllText(Source($"test-{n:00}.txt"), "scroll");
        await pane.Reload();
        pane.Query.Text = "test-";
        live.UpdateLayout();
        pane.BeginDrag(Row(1));
        pane.ExtendDrag(Row(3));
        rows.ScrollIntoView(rows.Items[49]);
        live.UpdateLayout();
        pane.ExtendDrag(Row(49));
        pane.EndDrag();
        check("range follows filtered rows across virtualization", pane.Selection.Length == 49 &&
            pane.Selection.Select(i => i.Name).ToHashSet().SetEquals(Enumerable.Range(1,49).Select(n => $"test-{n:00}.txt")));
        bool RejectedLateTarget()
        {
            try
            {
                FileDeckIO.Transfer([pair[1], Item("late.txt")], to, true, c =>
                {
                    File.WriteAllText(Target("late.txt"), "new");
                    return new(c.Suggestion);
                });
                return false;
            }
            catch (IOException) { return File.Exists(pair[1].Path) && File.ReadAllText(Target("late.txt")) == "new"; }
        }
    }
}
