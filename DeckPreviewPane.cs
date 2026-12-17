using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TokuControl;

// Shared by the always-on side pane and the large, explicitly requested view.
internal sealed class DeckPreviewPane : Border
{
    readonly bool automatic;
    readonly TextBlock name = Retro.Label("", Retro.Text, 13);
    readonly TextBlock type = Retro.Label("", Retro.Green, 11);
    readonly TextBlock info = Retro.Label("", Retro.Brush("#AABEE0"), 11);
    readonly Border canvas = new() { Background = Retro.Panel, ClipToBounds = true };
    readonly StackPanel controls, pages;
    readonly Button previous, next, smaller, larger, fit;
    readonly TextBlock counter = Retro.Label("", Retro.Cyan, 11);
    static readonly double[] levels = [1, 1.25, 1.5, 2, 3, 4];
    int zoom;
    uint total;
    int selectionCount = -1;
    CancellationTokenSource? loading;

    internal DeckItem? Item { get; private set; }
    internal uint Index { get; private set; }
    internal Task Pending { get; private set; } = Task.CompletedTask;
    internal UIElement? ContentView => canvas.Child;

    public DeckPreviewPane(bool automatic)
    {
        this.automatic = automatic;
        BorderBrush = Retro.Border; BorderThickness = new Thickness(1); Margin = new Thickness(3);
        Background = Retro.Panel;
        var dock = new DockPanel();
        Child = dock;
        void Place(FrameworkElement element, Dock side)
        {
            DockPanel.SetDock(element, side); dock.Children.Add(element);
        }
        var head = new DockPanel { Height = 32, Background = Retro.Brush("#101B36") };
        type.Margin = new Thickness(5, 0, 9, 0);
        DockPanel.SetDock(type, Dock.Right); head.Children.Add(type);
        var title = Retro.Label(UiLang.T("プレビュー", "PREVIEW"), Retro.Cyan);
        title.Margin = new Thickness(9, 0, 2, 0); head.Children.Add(title);
        Place(head, Dock.Top);
        foreach (var label in new[] { name, info })
        {
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            label.Margin = new Thickness(9, 5, 6, 5);
        }
        Place(name, Dock.Top);
        Place(new Border { Child = info, Height = 25, Background = Retro.Brush("#0B1430") }, Dock.Bottom);

        Button Tool(string label, string tip, Action action)
        {
            var button = Retro.Button(label, tip, action);
            button.Margin = new Thickness(1); button.Padding = new Thickness(4, 2, 4, 2);
            button.MinWidth = 24;
            return button;
        }
        previous = Tool("‹", UiLang.T("前のページ", "Previous page"), () => Move(-1));
        next = Tool("›", UiLang.T("次のページ", "Next page"), () => Move(1));
        counter.TextWrapping = TextWrapping.NoWrap;
        pages = Retro.Row(previous, counter, next);
        smaller = Tool("−", UiLang.T("縮小", "Zoom out"), () => Resize(zoom - 1));
        fit = Tool("FIT", UiLang.T("全体を表示", "Fit page"), () => Resize(0));
        larger = Tool("+", UiLang.T("拡大", "Zoom in"), () => Resize(zoom + 1));
        controls = Retro.Row(smaller, fit, larger);
        controls.HorizontalAlignment = HorizontalAlignment.Center;
        controls.Margin = new Thickness(0, 4, 0, 4);
        controls.Visibility = Visibility.Collapsed;
        // Wrap the tools for long page counts in the narrowest layout.
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        wrap.Children.Add(pages); wrap.Children.Add(controls);
        Place(wrap, Dock.Bottom);
        pages.Visibility = Visibility.Collapsed;
        dock.Children.Add(canvas);
        canvas.SizeChanged += (_, _) => Resize(zoom);
    }

    void Message(string text, Brush? brush = null)
    {
        var message = Retro.Label(text, brush ?? Retro.Brush("#AABEE0"), 13);
        message.TextAlignment = TextAlignment.Center;
        message.Margin = new Thickness(12);
        canvas.Child = message;
    }

    internal void Select(DeckItem? item, int count, uint page = 0)
    {
        if (ReferenceEquals(Item, item) && selectionCount == count) return;
        Stop();
        Item = item; selectionCount = count;
        zoom = 0; Index = page; total = 0;
        name.Text = item?.Name ?? ""; name.ToolTip = item?.Path;
        name.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        type.Text = item?.Kind.Length is > 0 and <= 8 ? item.Kind : "";
        info.Foreground = Retro.Brush("#AABEE0");
        info.Text = item == null ? UiLang.T("Space / F3   拡大表示", "Space / F3   Large view") :
            (item.Folder ? "" : item.Bytes + "    ") + item.Date;
        if (count > 1) Message(UiLang.T($"{count} 件選択中\n1件を選んでください", $"{count} selected\nSelect a single file"));
        else if (item == null) Message(UiLang.T("ファイルを選択すると\nここに表示されます", "Select a file to preview it here"));
        else if (item.Folder) Message(UiLang.T("フォルダー", "Folder"));
        else if (!FileDeckPreview.Supports(item)) Message(UiLang.T("プレビュー対象外の形式です", "No preview for this file type"));
        else Pending = ShowPage(item, page, automatic);
    }

    internal void Stop()
    {
        loading?.Cancel(); loading = null;
        Item = null; selectionCount = -1;
        canvas.Child = null;
        controls.Visibility = pages.Visibility = Visibility.Collapsed;
        Pending = Task.CompletedTask;
    }

    internal void Move(int delta)
    {
        long index = (long)Index + delta;
        if (Item == null || loading != null || index < 0 || index >= total) return;
        Pending = ShowPage(Item, (uint)index, false);
    }

    async Task ShowPage(DeckItem item, uint index, bool debounce)
    {
        using var request = new CancellationTokenSource();
        loading = request;
        previous.IsEnabled = next.IsEnabled = false;
        bool turning = total > 1 && canvas.Child is ScrollViewer;
        if (turning) { info.Text = UiLang.T("読み込み中…", "Loading…"); info.Foreground = Retro.Cyan; }
        else Message(UiLang.T("読み込み中…", "Loading…"));
        try
        {
            if (debounce) await Task.Delay(130, request.Token);
            var page = await FileDeckPreview.Load(item, index, automatic, request.Token);
            if (request.IsCancellationRequested) return;
            Index = index; total = page.Count;
            if (turning) { info.Text = item.Bytes + "    " + item.Date; info.Foreground = Retro.Brush("#AABEE0"); }
            if (page.View is Image image)
            {
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                canvas.Child = new ScrollViewer
                {
                    Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
                };
                counter.Text = $"{Index + 1}/{total}";
                pages.Visibility = total > 1 ? Visibility.Visible : Visibility.Collapsed;
                controls.Visibility = Visibility.Visible;
                Resize(zoom);
            }
            else canvas.Child = page.View;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (request.IsCancellationRequested) return;
            if (turning)
            {
                info.Text = UiLang.T("ページを表示できません", "Cannot load this page");
                info.Foreground = Retro.Amber;
                return;
            }
            Message(e is IOException && e is not FileNotFoundException ? e.Message :
                UiLang.T("表示できません。ファイルの状態やアクセス権を確認してください。",
                         "Cannot preview. Check the file and its permissions."), Retro.Amber);
        }
        finally
        {
            if (loading == request)
            {
                loading = null;
                previous.IsEnabled = Index > 0;
                next.IsEnabled = Index + 1 < total;
            }
        }
    }

    internal void Resize(int level)
    {
        if (canvas.Child is not ScrollViewer { Content: Image { Source: BitmapSource bitmap } image } scroll) return;
        zoom = Math.Clamp(level, 0, levels.Length - 1);
        double scale = Math.Min(Math.Max(1, canvas.ActualWidth - 12) / bitmap.PixelWidth,
                                Math.Max(1, canvas.ActualHeight - 12) / bitmap.PixelHeight) * levels[zoom];
        image.Width = bitmap.PixelWidth * scale; image.Height = bitmap.PixelHeight * scale;
        smaller.IsEnabled = zoom > 0; larger.IsEnabled = zoom < levels.Length - 1;
        fit.Content = zoom == 0 ? "FIT" : $"{levels[zoom] * 100:0}%";
        if (zoom == 0) scroll.ScrollToHome();
    }
}
