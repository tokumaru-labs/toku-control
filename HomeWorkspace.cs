using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    readonly WrapPanel homeOptions = new() { Margin = new Thickness(8, 0, 8, 4), Visibility = Visibility.Collapsed };
    readonly Dictionary<string, CheckBox> homeChoices = new();
    Button editHome = null!, pinHome = null!;
    bool editingHome, arrangingHome;
    HomeLayout Order => settings.Home;

    UIElement BuildHomeActions()
    {
        editHome = CommandButton("EDIT HOME", UiLang.T("見出しのドラッグや矢印でホームの順番を変更", "Reorder home cards using their headers or arrows"), () => EditHome(!editingHome));
        pinHome = CommandButton("PIN", "", () =>
        {
            Topmost = !Topmost;
            settings.Windows["home"] = WindowPlacement.Read(this);
            SyncPin();
            Save();
        });
        return Retro.Row(editHome, pinHome);
    }

    void SyncPin()
    {
        string hint = Topmost ? UiLang.T("最前面の固定を解除", "Unpin console") : UiLang.T("メイン画面を最前面に固定", "Keep console on top");
        pinHome.Content = Topmost ? "◆ PIN" : "◇ PIN";
        pinHome.Foreground = Topmost ? Retro.Green : Retro.Text;
        pinHome.ToolTip = hint;
        AutomationProperties.SetName(pinHome, hint);
        AutomationProperties.SetItemStatus(pinHome, Topmost ? "ON" : "OFF");
    }

    void EditHome(bool active)
    {
        CancelHomeDrag();
        if (section != "local") SelectSection("local");
        editingHome = active;
        LayoutHome();
        Footer.Text = active ? UiLang.T("見出しをドラッグ  /  ↑ 前へ  ↓ 次へ  /  自動保存", "DRAG A HEADER  /  ↑ EARLIER  ↓ LATER  /  AUTO-SAVE")
            : UiLang.T("ホーム  /  配置の編集を終了", "HOME / FINISHED EDITING");
    }

    ScrollViewer BuildWorkspace()
    {
        var scroll = new ScrollViewer { Content = board, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (!SystemParameters.HighContrast) scroll.SetResourceReference(StyleProperty, "ConsoleViewport");
        foreach (var card in panels.Values)
        {
            board.Children.Add(card);
            WireHomeCard(card);
        }
        homeOptions.Children.Add(Retro.Label(UiLang.T("ホームに表示", "ON HOME"), Retro.Cyan, 11));
        foreach (string id in HomeLayout.Primary)
        {
            string title = AutomationProperties.GetName(panels[id]).Split('/')[0].Trim();
            var choice = new CheckBox { Content = title, Foreground = Retro.Text, VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 3, 6, 3), FontSize = 11 };
            choice.Click += (_, _) => SetHomeVisible(id, choice.IsChecked == true);
            AutomationProperties.SetAutomationId(choice, "home-show-" + id);
            homeOptions.Children.Add(choice);
            homeChoices.Add(id, choice);
        }
        homeOptions.Children.Add(CommandButton("RESET ORDER", UiLang.T("並び順だけを初期状態に戻す", "Restore only the original order"), ResetOrder));
        homeOptions.Children.Add(Retro.Label(UiLang.T("見出しをドラッグ  /  ↑ 前へ  ↓ 次へ", "Drag headers  /  ↑ Earlier  ↓ Later"), Retro.Dim, 10));
        monitorDeck.OptionsChanged += LayoutHome;
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource == scroll && e.ViewportWidthChange != 0) LayoutHome();
        };
        Deactivated += (_, _) => CancelHomeDrag();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            if (dragSource != null) { CancelHomeDrag(); e.Handled = true; }
            else if (editingHome && !Descendants<ComboBox>(this).Any(c => c.IsDropDownOpen) && !monitorDeck.Terminal.IsKeyboardFocusWithin)
            {
                EditHome(false);
                e.Handled = true;
            }
        };
        return scroll;
    }

    bool SelectedCard(string id) => section != "local" ? section == id :
        monitorDeck.Cards.ContainsKey(id) ? monitorDeck.Selected(id) : !Order.Hidden.Contains(id);

    void LayoutHome()
    {
        if (arrangingHome || boardScroll == null) return;
        arrangingHome = true;
        try
        {
            bool home = section == "local";
            string[] ids = home ? Order.Main.Where(SelectedCard).ToArray() : [section];
            double minWidth = section == "system" ? 810 : 450;
            double width = Math.Max(minWidth, Math.Floor(boardScroll.ViewportWidth));
            board.Width = width;
            int columns = section == "system" ? 3 : Math.Clamp((int)(width / 342), 1, 3);
            foreach (var (id, card) in panels) card.Visibility = SelectedCard(id) ? Visibility.Visible : Visibility.Collapsed;
            if (board.ColumnDefinitions.Count != columns)
            {
                board.ColumnDefinitions.Clear();
                for (int i = 0; i < columns; ++i) board.ColumnDefinitions.Add(new());
            }
            board.RowDefinitions.Clear();
            int row = 0, col = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                var card = panels[ids[i]];
                card.SetMode(home, editingHome, i > 0, i < ids.Length - 1);
                KeyboardNavigation.SetTabIndex(card, i);
                // The monitor switches wrap into a partial row after a card is moved
                // or hidden. A terminal always needs a full row of its own.
                if (col == columns || col != 0 && card.Key == "terminal") { row++; col = 0; }
                int span = !home || card.Key == "terminal" ? columns : card.Key == "monitors" ? columns - col : 1;
                while (board.RowDefinitions.Count <= row) board.RowDefinitions.Add(new() { Height = GridLength.Auto });
                bool systemDetail = section == "system";
                if (systemDetail)
                {
                    board.RowDefinitions[0].Height = new GridLength(242);
                    board.RowDefinitions.Add(new() { Height = new GridLength(203) });
                }
                Grid.SetColumn(card, col);
                Grid.SetColumnSpan(card, span);
                Grid.SetRow(card, row);
                Grid.SetRowSpan(card, systemDetail ? 2 : 1);
                col += span;
            }
            homeOptions.Visibility = editingHome ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (id, choice) in homeChoices) choice.IsChecked = !Order.Hidden.Contains(id);
            string name = UiLang.Caption(editingHome ? "DONE" : "EDIT HOME");
            editHome.Content = name;
            editHome.Foreground = editingHome ? Retro.Green : Retro.Cyan;
            AutomationProperties.SetName(editHome, name);
            crtPreview.Visibility = section == "crt" ? Visibility.Visible : Visibility.Collapsed;
            SyncPin();
        }
        finally { arrangingHome = false; }
    }

    bool InHomeViewport(FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth == 0) return false;
        var bounds = element.TransformToAncestor(boardScroll).TransformBounds(new Rect(element.RenderSize));
        return Rect.Intersect(new Rect(boardScroll.RenderSize), bounds) is { Width: > 0, Height: > 0 };
    }

    void RevealCard(string id)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (shuttingDown || !panels[id].IsVisible) return;
            var card = panels[id];
            card.BringIntoView(new Rect(0, 0, card.ActualWidth, Math.Min(card.ActualHeight, 240)));
        }, DispatcherPriority.Loaded);
    }

    bool SaveHome()
    {
        if (store.Save(settings) is not string error) return true;
        Log("WARN", error);
        Footer.Text = UiLang.T("配置を保存できません。今回の起動中のみ有効です。", "LAYOUT SAVE FAILED / SESSION ONLY");
        return false;
    }

    void ResetOrder()
    {
        CancelHomeDrag();
        Order.Main = [.. HomeLayout.Defaults];
        LayoutHome();
        boardScroll.ScrollToHome();
        if (SaveHome()) Log("OK", "home order restored");
    }

    void SetHomeVisible(string key, bool visible)
    {
        if (!homeChoices.ContainsKey(key) || Order.Hidden.Contains(key) == !visible) return;
        if (visible) Order.Hidden.Remove(key); else Order.Hidden.Add(key);
        LayoutHome();
        SaveHome();
        if (visible) { RevealCard(key); if (key == "clock") RenderClock(DateTime.Now); }
    }
}
