using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TokuControl;

// Each card owns a single set of live controls. Moving it never recreates its contents.
internal sealed class HomeCard : Border
{
    internal string Key { get; }
    internal DockPanel Layout { get; } = new();
    internal TextBlock Footer { get; } = Retro.Label("", Retro.Dim, 10);
    internal TextBlock Handle { get; }
    internal DockPanel Header { get; } = new() { Height = 24, Background = Retro.Title };
    internal StackPanel Actions { get; } = new() { Orientation = Orientation.Horizontal };
    internal StackPanel Arrows { get; } = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    internal Button Previous { get; }
    internal Button Next { get; }

    internal HomeCard(string key, string title, UIElement? content = null)
    {
        Key = key;
        Background = Retro.Panel;
        BorderBrush = Retro.Border;
        BorderThickness = new Thickness(1);
        Margin = new Thickness(4);
        AutomationProperties.SetName(this, title);
        AutomationProperties.SetAutomationId(this, "home-" + key);
        var root = new DockPanel();
        Child = root;
        DockPanel.SetDock(Header, Dock.Top);
        root.Children.Add(Header);
        DockPanel.SetDock(Actions, Dock.Right);
        Header.Children.Add(Actions);
        Handle = Retro.Label(title, Retro.Text, 12);
        Handle.TextWrapping = TextWrapping.NoWrap;
        Handle.TextTrimming = TextTrimming.CharacterEllipsis;
        Handle.VerticalAlignment = VerticalAlignment.Stretch;
        Handle.Background = Brushes.Transparent;
        Handle.Margin = new Thickness(0);
        Handle.Padding = new Thickness(6, 5, 0, 0);
        Header.Children.Add(Handle);
        Actions.Children.Add(Arrows);
        Previous = ActionButton("↑", "previous", UiLang.T("前へ", "Earlier"));
        Next = ActionButton("↓", "next", UiLang.T("次へ", "Later"));
        Arrows.Children.Add(Previous);
        Arrows.Children.Add(Next);
        if (content != null) Layout.Children.Add(new Border { Padding = new Thickness(7), Child = content });
        else
        {
            var foot = new Border { Child = Footer, BorderBrush = Retro.Border, BorderThickness = new Thickness(0, 1, 0, 0),
                Background = Retro.Brush("#0A1030"), MinHeight = 22 };
            Footer.TextTrimming = TextTrimming.CharacterEllipsis;
            Footer.TextWrapping = TextWrapping.NoWrap;
            DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(foot);
        }
        root.Children.Add(Layout);
    }

    Button ActionButton(string text, string action, string hint)
    {
        var button = new Button { Content = text, ToolTip = hint, Width = 24, MinHeight = 20,
            Padding = new Thickness(0), Margin = new Thickness(1, 1, 2, 1), FontSize = 12 };
        AutomationProperties.SetAutomationId(button, "home-" + Key + "-" + action);
        AutomationProperties.SetName(button, AutomationProperties.GetName(this) + " / " + hint);
        return button;
    }

    internal void SetMode(bool home, bool editing, bool previous, bool next)
    {
        string title = AutomationProperties.GetName(this);
        Handle.Text = (home ? "⠿ " : "") + title;
        Handle.Cursor = home ? Cursors.SizeAll : Cursors.Arrow;
        Handle.ToolTip = home ? title + UiLang.T("  /  見出しをドラッグで並べ替え", "  /  Drag this header to reorder") : null;
        Arrows.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        Previous.IsEnabled = previous;
        Next.IsEnabled = next;
    }
}
