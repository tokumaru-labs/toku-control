using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using K = System.Windows.Input.Key;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    FileDeckWindow? fileDeck;
    internal void OpenFileDeck()
    {
        if (monitorClosing || shuttingDown) return;
        if (fileDeck == null)
        {
            fileDeck = new(settings, preview, Save, OpenDiskDeck, preview ? fileDeckCheckPaths : null);
            fileDeck.Apply(settings);
            fileDeck.Closed += (_, _) => fileDeck = null;
            fileDeck.Show();
            WindowPlacement.OverConsole(this, fileDeck);
        }
        if (fileDeck.WindowState == WindowState.Minimized) fileDeck.WindowState = WindowState.Normal;
        fileDeck.Activate();
    }
}

internal sealed class FileDeckWindow : RetroWindow
{
    enum Command { View, Rename, Copy, Move, Create, Recycle, Shell, Explorer }
    readonly Settings settings;
    readonly Action save;
    readonly UniformGrid panels = new() { Margin = new Thickness(3, 0, 3, 0) };
    readonly Dictionary<Command, Button> actions = [];
    readonly Dictionary<int, Button> modes = [];
    readonly Button route, pin, togglePreview;
    readonly Button disk;
    internal DeckPreviewPane Side { get; } = new(automatic: true);
    readonly ColumnDefinition previewColumn = new() { Width = new GridLength(3, GridUnitType.Star), MinWidth = 202 };
    readonly GridSplitter divider = new()
    {
        Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Retro.Brush("#27365A"),
        ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext
    };
    GridLength previewWidth;
    readonly TextBlock transfer = Retro.Label("", Retro.Cyan, 12);
    readonly string[] initial;
    readonly DockPanel work = new();
    readonly List<FilePane> panes = [];
    internal IReadOnlyList<FilePane> Panes => panes;
    internal int Count { get; private set; }
    internal FilePane Active => panes[active];
    internal FilePane Destination => panes[target];
    int active, target;
    public bool Busy { get; private set; }
    public bool Preview { get; }
    public List<string> Favorites => settings.FileFavorites;

    public FileDeckWindow(Settings settings, bool preview, Action save, Action<string?> showDisk, string[]? paths = null)
        : base("files", "GCM-90   /   FILE DECK", 1140, 720, true)
    {
        this.settings = settings; this.save = save; Preview = preview;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        initial = paths ?? [home, docs.Length == 0 ? home : docs, home, home];

        var bar = new DockPanel { Margin = new Thickness(5, 3, 5, 1) };
        var layouts = Retro.Row(Retro.Label("PANES", Retro.Dim, 11));
        foreach (int n in new[] { 1, 2, 4 })
        {
            var button = Retro.Button($" {n} ", n + UiLang.T(" 分割に切り替え", " pane layout"), () => SetMode(n));
            layouts.Children.Add(modes[n] = button);
        }
        route = Retro.Button("", UiLang.T("4分割時はクリックで転送先を変更", "Click to change the destination in four-pane mode"), () =>
        {
            do { target = (target + 1) % Count; } while (target == active && Count > 1);
            Sync();
        });
        layouts.Children.Add(route);
        bar.Children.Add(layouts);
        var tools = Retro.Row();
        void Add(Panel to, Command command, string label, string tip)
        {
            var b = Retro.Button(label, tip, () => _ = Execute(command));
            actions.Add(command, b); to.Children.Add(b);
        }
        togglePreview = Retro.Button(UiLang.T("プレビュー", "PREVIEW"), UiLang.T("右側のプレビューを表示 / 非表示", "Show or hide the preview pane"), TogglePreview);
        tools.Children.Add(togglePreview);
        disk = Retro.Button("DISK DECK", UiLang.T("作業中のフォルダーの容量を解析", "Analyze the active folder"), () =>
        {
            if (!Busy && Active.Ready) showDisk(Preview ? null : Active.Folder);
        });
        disk.Foreground = Retro.Green;
        tools.Children.Add(disk);
        Add(tools, Command.Explorer, "EXPLORER", UiLang.T("作業中のフォルダーをエクスプローラーで開く", "Open the active folder in File Explorer"));
        Add(tools, Command.Shell, ">_ PS", UiLang.T("ここで Windows PowerShell を別ウィンドウで起動", "Open a separate Windows PowerShell window here"));
        pin = Retro.Button("PIN", UiLang.T("最前面に固定", "Keep on top"), () => { Topmost = !Topmost; Sync(); });
        tools.Children.Add(pin);
        tools.Children.Add(Retro.Button("□", UiLang.T("最大化 / 元に戻す", "Maximize / Restore"), () =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
        DockPanel.SetDock(tools, Dock.Right); bar.Children.Add(tools);
        transfer.TextWrapping = TextWrapping.NoWrap; transfer.TextTrimming = TextTrimming.CharacterEllipsis;
        bar.Children.Add(transfer);
        DockPanel.SetDock(bar, Dock.Top); work.Children.Add(bar);
        var commands = new UniformGrid { Rows = 1, Margin = new Thickness(3, 1, 3, 2) };
        Add(commands, Command.Rename, UiLang.T("F2  名前変更", "F2  Rename"), UiLang.T("選択した項目の名前を変更", "Rename the selected item"));
        Add(commands, Command.View, UiLang.T("F3  表示", "F3  View"), UiLang.T("PDF・画像・テキストを拡大表示。その他は既定のアプリで開く", "Large PDF, image or text preview. Other formats open in the default app."));
        Add(commands, Command.Copy, UiLang.T("F5  コピー", "F5  Copy"), UiLang.T("表示中の転送先にコピー / 上書きなし", "Copy to the indicated destination without overwriting"));
        Add(commands, Command.Move, UiLang.T("F6  移動", "F6  Move"), UiLang.T("表示中の転送先に移動 / 上書きなし", "Move to the indicated destination without overwriting"));
        Add(commands, Command.Create, UiLang.T("F7  新規", "F7  New"), UiLang.T("新しいフォルダーを作成", "Create a folder"));
        Add(commands, Command.Recycle, UiLang.T("Del  ごみ箱", "Del  Recycle"), UiLang.T("選択した項目をごみ箱へ", "Move selected items to the Recycle Bin"));
        actions[Command.Recycle].Foreground = Retro.Red;
        DockPanel.SetDock(commands, Dock.Bottom); work.Children.Add(commands);
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7, GridUnitType.Star), MinWidth = 506 });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(previewColumn);
        body.Children.Add(panels);
        Grid.SetColumn(divider, 1); body.Children.Add(divider);
        Grid.SetColumn(Side, 2); body.Children.Add(Side);
        work.Children.Add(body); Layout.Children.Add(work);
        Footer.Text = preview ? UiLang.T("PREVIEW   /   読み取り専用・外部起動なし", "PREVIEW   /   Read only · External apps disabled") :
            UiLang.T("ドラッグ  範囲選択    Tab  ペイン切替    Ctrl+L  パス    Ctrl+F  絞り込み    Ctrl+T / W  タブ    Ctrl+R  更新", "Drag  Select range    Tab  Switch pane    Ctrl+L  Path    Ctrl+F  Filter    Ctrl+T / W  Tabs    Ctrl+R  Refresh");
        Footer.Foreground = Retro.Brush("#9CB6D7");
        PreviewKeyDown += OnShortcut;
        Closing += (_, e) => { if (Busy) { e.Cancel = true; Footer.Text = UiLang.T("処理中です。完了までお待ちください。", "Working. Wait for the operation to finish."); } };
        Closed += (_, _) => { Side.Stop(); foreach (var p in panes) p.Stop(); };
        SetMode(2);
    }

    internal void TogglePreview()
    {
        if (Side.Visibility == Visibility.Visible)
        {
            previewWidth = previewColumn.Width;
            Side.Visibility = divider.Visibility = Visibility.Collapsed;
            previewColumn.MinWidth = 0; previewColumn.Width = new GridLength(0);
            Side.Stop();
        }
        else
        {
            previewColumn.MinWidth = 202; previewColumn.Width = previewWidth;
            Side.Visibility = divider.Visibility = Visibility.Visible;
        }
        Sync();
    }

    internal void SetMode(int count)
    {
        if (Busy || count is not (1 or 2 or 4)) return;
        int previous = Count;
        Count = count;
        if (active >= count) active = 0;
        target = count == 1 ? 0 : active ^ 1;
        panels.Rows = count == 4 ? 2 : 1; panels.Columns = count == 1 ? 1 : 2;
        while (panes.Count < count)
        {
            var pane = new FilePane(this, panes.Count, initial[panes.Count]);
            panes.Add(pane); panels.Children.Add(pane);
        }
        for (int i = 0; i < panes.Count; i++)
        {
            panes[i].Visibility = i < count ? Visibility.Visible : Visibility.Collapsed;
            if (i >= previous && i < count) _ = panes[i].Reload();
        }
        foreach (var (n, b) in modes) b.Background = n == Count ? Retro.Title : Retro.Background;
        Sync();
    }

    public void ActivatePane(FilePane pane)
    {
        int index = panes.IndexOf(pane);
        if (index < 0 || index >= Count || active == index || Busy) return;
        active = index;
        target = active ^ 1;
        Sync();
    }

    internal void Sync()
    {
        if (panes.Count < Count || Count == 0) return;
        for (int i = 0; i < Count; i++) panes[i].Highlight(i == active);
        pin.Foreground = Topmost ? Retro.Green : Retro.Text;
        int selected = Active.Rows.SelectedItems.Count;
        bool show = Side.Visibility == Visibility.Visible;
        disk.IsEnabled = !Busy && Active.Ready;
        togglePreview.Background = show ? Retro.Title : Retro.Background;
        togglePreview.Foreground = show ? Retro.Cyan : Retro.Text;
        if (show) Side.Select(Active.Ready && selected == 1 ? Active.Rows.SelectedItem as DeckItem : null, selected);
        bool canTransfer = Count > 1 && Destination.Ready && !FileDeckIO.Paths.Equals(Active.Folder, Destination.Folder);
        route.Content = Count == 1 ? $"[{Active.Id}]" : $" {Active.Id} → {Destination.Id} " + (Count == 4 ? "▾" : "");
        route.Foreground = Retro.Green; route.IsHitTestVisible = Count == 4; route.Focusable = Count == 4;
        transfer.Text = Count == 1 ? "SINGLE" : canTransfer ? UiLang.T("転送先  ", "To  ") + new DirectoryInfo(Destination.Folder).Name : UiLang.T("転送先を確認", "Check destination");
        transfer.ToolTip = Count == 1 ? Active.Folder : Destination.Folder;
        foreach (var (command, button) in actions)
        {
            button.IsEnabled = !Busy && Active.Ready && command switch
            {
                Command.View => selected == 1,
                Command.Rename => !Preview && selected == 1,
                Command.Copy or Command.Move => !Preview && selected > 0 && canTransfer,
                Command.Recycle => !Preview && selected > 0,
                _ => !Preview
            };
        }
    }

    public void ToggleFavorite(string folder)
    {
        if (Preview || Busy) return;
        if (Favorites.RemoveAll(p => FileDeckIO.Paths.Equals(p, folder)) == 0)
        {
            if (Favorites.Count == 32) { Footer.Text = UiLang.T("お気に入りは32件までです。", "Limit of 32 favorites reached."); return; }
            Favorites.Add(folder);
        }
        save();
        foreach (var p in panes) p.UpdateStar();
    }

    void OnShortcut(object sender, KeyEventArgs e)
    {
        if (Busy) return;
        var key = e.Key == K.System ? e.SystemKey : e.Key;
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (key)
            {
                case K.C or K.X when Active.Rows.IsKeyboardFocusWithin:
                    if(!Preview && !e.IsRepeat && Active.Ready && Active.Selection is {Length:>0} selected)
                    {
                        try
                        {
                            var files=FileDeckIO.ClipboardPaths(selected);
                            DiskShellMenu.ToClipboard(files,key==K.X);
                            Footer.Text=(key==K.X?UiLang.T("切り取り","Cut"):UiLang.T("コピー","Copied"))+
                                UiLang.T($"   /   {files.Length:N0} 件",$"   /   {files.Length:N0} items");
                        }
                        catch(Exception ex) { Error(ex); }
                    }
                    break;
                case K.L: Active.Address.Focus(); Active.Address.SelectAll(); break;
                case K.F: Active.Query.Focus(); Active.Query.SelectAll(); break;
                case K.T: if (!e.IsRepeat) Active.NewTab(); break;
                case K.W: if (!e.IsRepeat) Active.RemoveTab(); break;
                case K.R: if (!e.IsRepeat) _ = Active.Reload(); break;
                default: return;
            }
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key is K.Left or K.Right) Active.History(key == K.Right);
        else if (key == K.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && Count > 1)
        {
            ActivatePane(panes[(active + (Keyboard.Modifiers == ModifierKeys.Shift ? Count - 1 : 1)) % Count]);
            Active.Rows.Focus();
        }
        else if (key == K.Space && Keyboard.Modifiers == ModifierKeys.None && Active.Rows.IsKeyboardFocusWithin)
        {
            // Space must never hand an unknown file to the shell or hijack text entry.
            if (!Active.Ready || Active.Rows.SelectedItems.Count != 1 || Active.Rows.SelectedItem is not DeckItem item ||
                !FileDeckPreview.Supports(item)) return;
            if (!e.IsRepeat) View(item);
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is not TextBox)
        {
            Command? command = key switch
            {
                K.F2 => Command.Rename, K.F3 => Command.View, K.F5 => Command.Copy, K.F6 => Command.Move,
                K.F7 => Command.Create, K.Delete when Active.Rows.IsKeyboardFocusWithin => Command.Recycle, _ => null
            };
            if (command == null) return;
            if (!e.IsRepeat && actions[command.Value].IsEnabled) _ = Execute(command.Value);
        }
        else return;
        e.Handled = true;
    }

    bool Confirm(string message) => MessageBox.Show(this, message, "FILE DECK", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    void Error(Exception ex) => MessageBox.Show(this, ex.Message, "FILE DECK", MessageBoxButton.OK, MessageBoxImage.Warning);

    public void OpenFile(DeckItem item)
    {
        if (Busy) return;
        if (Preview) { View(item); return; }
        try { FileDeckIO.OpenAssociated(item.Path, Confirm, start => Process.Start(start)?.Dispose()); }
        catch (Exception ex) { Error(ex); }
    }

    void View(DeckItem item)
    {
        if (!FileDeckPreview.Supports(item))
        {
            if (!Preview) OpenFile(item);
            else Footer.Text = UiLang.T("この種類はプレビュー対象外です。", "No preview for this file type.");
            return;
        }
        try
        {
            var view = new DeckPreviewPane(automatic: false);
            var dialog = new RetroWindow("view", "FILE DECK   /   PREVIEW", Math.Min(980, ActualWidth - 20), Math.Min(780, ActualHeight - 20))
                { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            dialog.Footer.Text = UiLang.T("ESC  閉じる", "ESC  Close") +
                (item.Kind == "PDF" ? UiLang.T("    /    ← →  ページ送り", "    /    ← →  Turn page") : "");
            dialog.Layout.Children.Add(view);
            dialog.Closed += (_, _) => view.Stop();
            dialog.PreviewKeyDown += (_, e) =>
            {
                if (item.Kind != "PDF" || e.Key is not (K.Left or K.Right)) return;
                view.Move(e.Key == K.Left ? -1 : 1); e.Handled = true;
            };
            view.Select(item, 1, ReferenceEquals(item, Side.Item) ? Side.Index : 0);
            dialog.ShowDialog();
        }
        catch (Exception e) { if (IsVisible) Error(e); }
    }

    string? AskName(string title, string name)
    {
        var dialog = new RetroWindow("name", title, 480, 144)
            { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var field = new TextBox { Text = name, Margin = new Thickness(8), Padding = new Thickness(5), FontSize = 14,
            Background = Retro.Panel, Foreground = Retro.Text, CaretBrush = Retro.Cyan };
        var accept = Retro.Button("  OK  ", UiLang.T("決定", "Confirm"), () => dialog.DialogResult = true);
        accept.IsDefault = true;
        var buttons = Retro.Row(accept, Retro.Button(UiLang.T("キャンセル", "Cancel"), UiLang.T("戻る", "Go back"), () => dialog.DialogResult = false));
        buttons.HorizontalAlignment = HorizontalAlignment.Right; buttons.Margin = new Thickness(5, 0, 5, 0);
        dialog.Layout.Children.Add(Retro.Col(field, buttons));
        dialog.Footer.Text = UiLang.T("ENTER  決定    /    ESC  キャンセル    /    同名の項目は上書きしません", "ENTER  Confirm    /    ESC  Cancel    /    No overwriting");
        dialog.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
        return dialog.ShowDialog() == true ? field.Text : null;
    }

    internal ConflictDecision? AskConflict(TransferConflict conflict, string destination, bool move)
    {
        string verb = move ? UiLang.T("移動", "Move") : UiLang.T("コピー", "Copy");
        string title = UiLang.T("同名の項目", "Name conflict");
        var dialog = new RetroWindow("conflict", $"FILE DECK   /   {verb}   /   {title}   {conflict.Number} / {conflict.Count}", 540, 220)
            { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height };
        var existing = Retro.Label(conflict.Item.Name, Retro.Cyan, 15);
        existing.TextWrapping = TextWrapping.NoWrap;
        existing.TextTrimming = TextTrimming.CharacterEllipsis;
        existing.ToolTip = conflict.Item.Name;
        var path = Retro.Label(destination, Retro.Text);
        path.TextWrapping = TextWrapping.NoWrap;
        path.TextTrimming = TextTrimming.CharacterEllipsis;
        path.ToolTip = destination;
        var field = new TextBox
        {
            Text = conflict.Suggestion, FontSize = 14, Padding = new Thickness(5), Margin = new Thickness(3),
            Background = Retro.Panel, Foreground = Retro.Text, CaretBrush = Retro.Cyan, BorderBrush = Retro.Border
        };
        string newName = UiLang.T("別名で保存", "Save as");
        System.Windows.Automation.AutomationProperties.SetName(field, newName);
        var all = new CheckBox
        {
            Content = UiLang.T("残りの重複にも適用する（別名は自動で連番）", "Apply to remaining conflicts (auto-number new names)"),
            Foreground = Retro.Text, Margin = new Thickness(4, 7, 3, 7),
            Visibility = conflict.Number < conflict.Count ? Visibility.Visible : Visibility.Hidden
        };
        ConflictDecision? decision = null;
        void Choose(string? name)
        {
            decision = new(name, all.IsChecked == true);
            dialog.DialogResult = true;
        }
        var skip = Retro.Button(UiLang.T("スキップ", "Skip"), UiLang.T("この項目を転送しない", "Leave this item in place"), () => Choose(null));
        var saveAs = Retro.Button(newName, UiLang.T("指定した名前で転送", "Transfer with this name"), () => Choose(field.Text));
        saveAs.Foreground = Retro.Green;
        saveAs.IsEnabled = field.Text.Length > 0;
        field.TextChanged += (_, _) => saveAs.IsEnabled = !string.IsNullOrWhiteSpace(field.Text);
        var cancel = Retro.Button(UiLang.T("すべてキャンセル", "Cancel batch"), UiLang.T("何も転送せずに戻る", "Return without transferring anything"), () => dialog.DialogResult = false);
        var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(skip); buttons.Children.Add(saveAs); buttons.Children.Add(cancel);
        var message = Retro.Label(conflict.Problem ?? UiLang.T("転送先に同名の項目があります。", "An item with this name already exists at the destination."), Retro.Amber);
        var body = Retro.Col(message, existing, path, Retro.Label(UiLang.T("新しい名前", "New name")), field, all, buttons);
        body.Margin = new Thickness(13, 9, 13, 10);
        dialog.Layout.Children.Add(body);
        dialog.Footer.Text = UiLang.T("上書きはしません。すべての重複を確認してから転送します。", "No overwriting. Transfer starts after all conflicts are resolved.");
        dialog.Footer.Foreground = Retro.Brush("#9CB6D7");
        dialog.Loaded += (_, _) =>
        {
            field.Focus();
            int dot = field.Text.LastIndexOf('.');
            field.Select(0, !conflict.Item.Folder && dot > 0 ? dot : field.Text.Length);
        };
        dialog.ShowDialog();
        return decision;
    }

    async Task Execute(Command command)
    {
        if (Busy || !actions[command].IsEnabled) return;
        var source = Active; var destination = Destination;
        var selected = source.Selection;
        string from = source.Folder, to = destination.Folder;
        if (command == Command.View)
        {
            if (selected[0].Folder) await source.Navigate(selected[0].Path);
            else View(selected[0]);
            return;
        }
        if (Preview) return;
        if (command is Command.Shell or Command.Explorer)
        {
            try
            {
                var start = command == Command.Shell ? FileDeckIO.Shell(from) :
                    FileDeckIO.Explorer(from);
                Process.Start(start)?.Dispose();
            }
            catch (Exception e) { Error(e); }
            return;
        }
        Busy = true;
        bool changed = false;
        try
        {
            string names = string.Join("\n", selected.Take(6).Select(i => i.Name)) +
                (selected.Length > 6 ? (UiLang.En ? $"\n… and {selected.Length - 6} more" : $"\n… ほか {selected.Length - 6} 件") : "");
            string? name = null;
            switch (command)
            {
                case Command.Rename:
                    name = AskName(UiLang.T("FILE DECK   /   名前変更", "FILE DECK   /   Rename"), selected[0].Name);
                    if (name == null || name == selected[0].Name) return;
                    break;
                case Command.Create:
                    name = AskName(UiLang.T("FILE DECK   /   新規フォルダー", "FILE DECK   /   New folder"), UiLang.T("新しいフォルダー", "New folder"));
                    if (name == null) return;
                    break;
                case Command.Copy:
                case Command.Move:
                    string verb = command == Command.Copy ? UiLang.T("コピー", "Copy") : UiLang.T("移動", "Move");
                    if (!Confirm((UiLang.En ? $"{verb} {selected.Length} item(s)?\n\n[{source.Id}]  {from}\n → [{destination.Id}]  {to}\n\n{names}\n\nExisting files will not be overwritten." : $"{selected.Length} 件を{verb}しますか？\n\n[{source.Id}]  {from}\n → [{destination.Id}]  {to}\n\n{names}\n\n同名の項目は上書きしません。"))) return;
                    break;
                case Command.Recycle:
                    if (!Confirm((UiLang.En ? $"Move {selected.Length} item(s) to the Recycle Bin?\n\n{from}\n{names}\n\nIf Windows offers to delete permanently, cancel." : $"{selected.Length} 件をごみ箱へ移動しますか？\n\n{from}\n{names}\n\nWindows が完全な削除を提案した場合は、キャンセルしてください。"))) return;
                    break;
            }

            changed = true;
            work.IsEnabled = false;
            Footer.Text = "WORKING   /   " + command.ToString().ToUpperInvariant();
            if (command is Command.Copy or Command.Move)
            {
                bool move = command == Command.Move;
                var result = await Task.Run(() => FileDeckIO.Transfer(selected, to, move,
                    conflict => Dispatcher.Invoke(() => AskConflict(conflict, to, move))));
                changed = result is { Completed: > 0 };
                if (result == null)
                    Footer.Text = UiLang.T("キャンセル   /   転送していません", "Cancelled   /   Nothing transferred");
                else
                    Footer.Text = UiLang.En
                        ? $"{command}   /   {result.Completed} completed    {result.Renamed} renamed    {result.Skipped} skipped"
                        : $"{(move ? "移動" : "コピー")}   /   完了 {result.Completed} 件（うち別名 {result.Renamed} 件）    スキップ {result.Skipped} 件";
                return;
            }
            if (command == Command.Recycle)
                FileDeckIO.Recycle(selected, new WindowInteropHelper(this).Handle);
            else
                await Task.Run(() =>
                {
                    if (command == Command.Rename) FileDeckIO.Rename(selected[0], name!);
                    else if (command == Command.Create) FileDeckIO.NewFolder(from, name!);
                });
            Footer.Text = (UiLang.En ? $"OK   /   {command.ToString().ToUpperInvariant()}    {(command == Command.Create ? 1 : selected.Length)} item(s)" : $"OK   /   {command.ToString().ToUpperInvariant()}    {(command == Command.Create ? 1 : selected.Length)} 件");
        }
        catch (Exception ex) { Footer.Text = UiLang.T("STOP   /   内容を確認してください", "STOP   /   Check the results"); Error(ex); }
        finally
        {
            if (changed)
            {
                foreach (var pane in panes.Take(Count)) _ = pane.Reload();
            }
            Busy = false; work.IsEnabled = true; Sync(); source.Rows.Focus();
        }
    }
}
