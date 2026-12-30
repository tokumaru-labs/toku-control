using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TokuControl;

internal partial class FilePane : UserControl
{
    sealed class Page(string folder)
    {
        public string Folder = folder;
        public readonly Stack<string> Back = new(), Next = new();
        public string Filter = "";
    }

    readonly FileDeckWindow deck;
    readonly List<Page> pages = [];
    Page page;
    CancellationTokenSource? loading;
    bool disposed;
    List<DeckItem> entries = [];
    public char Id { get; }
    public string Folder => page.Folder;
    public bool Ready { get; private set; }
    public DeckItem[] Selection => Rows.SelectedItems.Cast<DeckItem>().ToArray();
    public Task Pending { get; private set; } = Task.CompletedTask;

    public FilePane(FileDeckWindow owner, int index, string path)
    {
        InitializeComponent();
        if (UiLang.En)
        {
            AddTab.ToolTip = "New tab  Ctrl+T";
            CloseTab.ToolTip = "Close tab  Ctrl+W";
            Back.ToolTip = "Back  Alt+←";
            Forward.ToolTip = "Forward  Alt+→";
            Up.ToolTip = "Parent folder  Backspace";
            Places.ToolTip = "Drives and favorites";
            Star.ToolTip = "Toggle favorite";
            System.Windows.Automation.AutomationProperties.SetName(Address, "Folder path");
            Address.ToolTip = "Enter a full path and press Enter  /  Ctrl+L";
            Refresh.Content = "Refresh";
            Refresh.ToolTip = "Refresh  Ctrl+R";
            Clear.ToolTip = "Clear filter";
            System.Windows.Automation.AutomationProperties.SetName(Query, "Filter by name");
            Query.ToolTip = "Filter this folder by name  Ctrl+F";
            NameColumn.Header = "NAME";
        }
        Id = (char)('A' + index); Channel.Text = $"[{Id}]";
        deck = owner;
        pages.Add(page = new(path));
        PreviewMouseDown += (_, _) => deck.ActivatePane(this);
        GotKeyboardFocus += (_, _) => deck.ActivatePane(this);
        Rows.SizeChanged += (_, _) => Rows.Columns[3].Visibility = Rows.ActualWidth < 410 ? Visibility.Collapsed : Visibility.Visible;
        Rows.SelectionChanged += (_, _) => { UpdateSummary(); deck.Sync(); };
        EnableDragSelection();
        Rows.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject d &&
                ItemsControl.ContainerFromElement(Rows, d) is DataGridRow row) Open((DeckItem)row.Item);
        };
        Rows.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; if (Rows.SelectedItem is DeckItem item) Open(item); }
            if (e.Key == Key.Back) { e.Handled = true; ParentFolder(); }
        };
        Back.Click += (_, _) => History(false); Forward.Click += (_, _) => History(true);
        Up.Click += (_, _) => ParentFolder();
        Address.LostKeyboardFocus += (_, _) => { if (Ready) Address.Text = Folder; };
        Address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; _ = Navigate(Address.Text.Trim().Trim('"')); Rows.Focus(); }
            if (e.Key == Key.Escape) { Address.Text = Folder; Rows.Focus(); }
        };
        Query.TextChanged += (_, _) => { page.Filter = Query.Text; Filter(); };
        Query.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Query.Clear(); Rows.Focus(); }
            if (e.Key == Key.Enter) { Rows.Focus(); if (Rows.Items.Count > 0) Rows.SelectedIndex = 0; }
        };
        Clear.Click += (_, _) => Query.Clear();
        Refresh.Click += (_, _) => _ = Reload();
        Places.Click += (_, _) => ShowPlaces();
        Star.Click += (_, _) => deck.ToggleFavorite(Folder);
        Star.IsEnabled = !deck.Preview;
        AddTab.Click += (_, _) => NewTab();
        CloseTab.Click += (_, _) => RemoveTab();
        TabScroll.PreviewMouseWheel += (_, e) => { TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - e.Delta); e.Handled = true; };
        RenderTabs();
    }

    public void Open(DeckItem item)
    {
        if (!Ready || deck.Busy) return;
        if (item.Folder) _ = Navigate(item.Path);
        else deck.OpenFile(item);
    }

    public void ParentFolder()
    {
        if (Path.GetDirectoryName(Folder) is string path) _ = Navigate(path);
    }

    public void Highlight(bool active)
    {
        Frame.BorderBrush = active ? Retro.Cyan : Retro.Border;
        Head.Background = active ? Retro.Title : Retro.Brush("#101B36");
        Channel.Foreground = active ? Retro.Cyan : Retro.Text;
    }

    public void UpdateStar() => Star.Content = deck.Favorites.Contains(Folder, FileDeckIO.Paths) ? "★" : "☆";

    void ShowPlaces()
    {
        var menu = new ContextMenu { PlacementTarget = Places };
        void Add(string label, string path)
        {
            if (path.Length == 0) return;
            var item = new MenuItem { Header = label, ToolTip = path };
            item.Click += (_, _) => _ = Navigate(path);
            menu.Items.Add(item);
        }
        Add(UiLang.T("ホーム", "Home"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Add(UiLang.T("デスクトップ", "Desktop"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(UiLang.T("ドキュメント", "Documents"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add(UiLang.T("ダウンロード", "Downloads"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        menu.Items.Add(new Separator());
        foreach (var d in Environment.GetLogicalDrives()) Add(d, d);
        if (deck.Favorites.Count > 0) menu.Items.Add(new Separator());
        foreach (var p in deck.Favorites) Add("★  " + p, p);
        menu.IsOpen = true;
    }

    public void NewTab()
    {
        if (pages.Count >= 12 || disposed) return;
        pages.Add(new(Folder)); SwitchPage(pages[^1]);
    }
    public void RemoveTab()
    {
        if (pages.Count < 2) return;
        int index = pages.IndexOf(page);
        pages.Remove(page); SwitchPage(pages[Math.Min(index, pages.Count - 1)]);
    }
    void SwitchPage(Page target)
    {
        page = target; entries = []; Ready = false;
        Query.Text = page.Filter;
        RenderTabs(); _ = Reload();
    }
    void RenderTabs()
    {
        Tabs.Children.Clear();
        foreach (var tab in pages)
        {
            string name = Path.GetFileName(tab.Folder);
            var b = Retro.Button("", tab.Folder, () => SwitchPage(tab));
            b.Content = new TextBlock { Text = name.Length == 0 ? tab.Folder : name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 132 };
            if (tab == page) { b.Background = Retro.Brush("#173877"); b.Foreground = Retro.Cyan; b.BorderBrush = Retro.Cyan; }
            Tabs.Children.Add(b);
            if (tab == page) b.Loaded += (_, _) => b.BringIntoView();
        }
        CloseTab.IsEnabled = pages.Count > 1;
        AddTab.IsEnabled = pages.Count < 12;
        Back.IsEnabled = page.Back.Count > 0;
        Forward.IsEnabled = page.Next.Count > 0;
        Up.IsEnabled = Path.GetDirectoryName(Folder) != null;
        UpdateStar();
    }

    public void History(bool forward)
    {
        if ((forward ? page.Next : page.Back).TryPeek(out var path)) _ = Navigate(path, forward ? 1 : -1);
    }
    public void Stop() { EndDrag(); disposed = true; loading?.Cancel(); }
    public Task Reload() => Navigate(Folder);
    public Task Navigate(string path, int history = 0) => Pending = LoadFolder(path, history);

    async Task LoadFolder(string path, int history)
    {
        if (disposed) return;
        EndDrag();
        loading?.Cancel();
        using var request = new CancellationTokenSource();
        loading = request;
        Ready = false;
        Rows.ItemsSource = null;
        Address.Text = path; Summary.Text = "READING..."; Empty.Text = "";
        deck.Sync();
        try
        {
            string next = FileDeckIO.FolderPath(path);
            var found = await Task.Run(() => FileDeckIO.Read(next, request.Token), request.Token);
            if (request.IsCancellationRequested) return;
            if (!FileDeckIO.Paths.Equals(next, Folder))
            {
                if (history == 0) { page.Back.Push(Folder); page.Next.Clear(); }
                else if (history < 0) { page.Back.Pop(); page.Next.Push(Folder); }
                else { page.Next.Pop(); page.Back.Push(Folder); }
                page.Folder = next; Query.Clear();
            }
            Address.Text = Folder; Address.CaretIndex = Address.Text.Length; Address.ScrollToEnd();
            Address.ToolTip = Folder + "   /   Ctrl+L";
            _ = Dispatcher.BeginInvoke(() => { if (!Address.IsKeyboardFocused) Address.ScrollToHorizontalOffset(Address.ExtentWidth); });
            entries = found;
            Ready = true;
            RenderTabs(); Filter();
        }
        catch (Exception ex)
        {
            if (request.IsCancellationRequested) return;
            entries = []; Address.Text = Folder;
            Empty.Text = UiLang.T("フォルダーを開けません。\n", "Could not open the folder.\n") + ex.Message;
            Summary.Text = UiLang.T("READ ERROR  /  パスを変更するか「更新」", "READ ERROR  /  Change the path or refresh");
        }
        finally
        {
            if (loading == request) { loading = null; if (!disposed) deck.Sync(); }
        }
    }

    void Filter()
    {
        if (!Ready) return;
        EndDrag();
        string filter = page.Filter.Trim();
        Rows.ItemsSource = filter.Length == 0 ? entries :
            entries.Where(x => x.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        Empty.Text = Rows.Items.Count > 0 ? "" : entries.Count == 0 ? UiLang.T("空のフォルダー", "Empty folder") : UiLang.T("一致する項目はありません", "No matching items");
        UpdateSummary();
    }

    void UpdateSummary()
    {
        if (Ready) Summary.Text = (UiLang.En ? $"  {Rows.Items.Count:N0} / {entries.Count:N0} items     {Rows.SelectedItems.Count:N0} selected" : $"  {Rows.Items.Count:N0} / {entries.Count:N0} 件     選択 {Rows.SelectedItems.Count:N0} 件");
    }
}
