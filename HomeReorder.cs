using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TokuControl;

public sealed partial class ConsoleWindow
{
    // Header-only, in-process capture. No file/text drag data crosses the window.
    readonly DispatcherTimer dragScroll = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(45) };
    HomeCard? dragSource, dragTarget;
    Point dragStart;
    bool dragging;

    void WireHomeCard(HomeCard card)
    {
        card.Previous.Click += (_, _) => StepHome(card, -1);
        card.Next.Click += (_, _) => StepHome(card, 1);
        var handle = card.Handle;
        handle.MouseLeftButtonDown += (_, e) =>
        {
            if (section != "local" || dragSource != null || !handle.CaptureMouse()) return;
            dragSource = card;
            dragStart = e.GetPosition(this);
            e.Handled = true;
        };
        handle.MouseMove += (_, e) =>
        {
            if (dragSource != card) return;
            if (e.LeftButton != MouseButtonState.Pressed) { CancelHomeDrag(); return; }
            var point = e.GetPosition(this);
            if (!dragging)
            {
                if (Math.Abs(point.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(point.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragging = true;
                card.Header.Background = Retro.Brush("#394868");
                card.Opacity = .72;
                dragScroll.Tick += ScrollDrag;
                dragScroll.Start();
            }
            TrackHomeDrag(point);
            e.Handled = true;
        };
        handle.MouseLeftButtonUp += (_, e) =>
        {
            if (dragSource != card) return;
            if (dragging) TrackHomeDrag(e.GetPosition(this));
            var target = dragTarget;
            CancelHomeDrag();
            if (target != null) MoveHome(card, target.Key);
            e.Handled = true;
        };
        handle.LostMouseCapture += (_, _) => { if (dragSource == card) CancelHomeDrag(); };
    }

    bool ContainsPoint(FrameworkElement item, Point point) =>
        item.IsVisible && new Rect(item.RenderSize).Contains(TranslatePoint(point, item));

    HomeCard? CardAt(HomeCard source, Point point)
    {
        if (!ContainsPoint(this, point) || !ContainsPoint(boardScroll, point)) return null;
        return panels.Values.FirstOrDefault(c => c != source && ContainsPoint(c, point));
    }

    void TrackHomeDrag(Point point)
    {
        if (dragSource == null) return;
        var target = CardAt(dragSource, point);
        if (target == dragTarget) return;
        ClearDropHighlight();
        dragTarget = target;
        if (target != null)
        {
            target.Header.Background = Retro.Brush("#075C68");
            target.BorderBrush = Retro.Cyan;
        }
        Footer.Text = target != null
            ? UiLang.T("ここに移動  /  Esc で中止", "DROP HERE  /  ESC TO CANCEL")
            : UiLang.T("移動先のパネルに重ねて離す  /  Esc で中止", "DROP ON A CARD  /  ESC TO CANCEL");
    }

    void ScrollDrag(object? sender, EventArgs e)
    {
        if (!dragging || Mouse.LeftButton != MouseButtonState.Pressed) { CancelHomeDrag(); return; }
        var point = Mouse.GetPosition(this);
        var viewer = boardScroll;
        if (!ContainsPoint(viewer, point)) { ClearDropHighlight(); return; }
        double y = TranslatePoint(point, viewer).Y;
        if (y < 24) viewer.ScrollToVerticalOffset(viewer.VerticalOffset - 14);
        else if (y > viewer.ViewportHeight - 24) viewer.ScrollToVerticalOffset(viewer.VerticalOffset + 14);
        TrackHomeDrag(point);
    }

    void ClearDropHighlight()
    {
        if (dragTarget != null)
        {
            dragTarget.Header.Background = Retro.Title;
            dragTarget.BorderBrush = Retro.Border;
            dragTarget = null;
        }
    }

    void CancelHomeDrag()
    {
        if (dragSource == null) return;
        dragScroll.Stop();
        dragScroll.Tick -= ScrollDrag;
        ClearDropHighlight();
        var card = dragSource;
        dragSource = null;
        card.Opacity = 1;
        card.Header.Background = Retro.Title;
        if (card.Handle.IsMouseCaptured) card.Handle.ReleaseMouseCapture();
        if (dragging) Footer.Text = "HOME / GCM-90";
        dragging = false;
    }

    void StepHome(HomeCard card, int step)
    {
        var visible = Order.Main.Where(SelectedCard).ToList();
        int index = visible.IndexOf(card.Key);
        if (index >= 0 && index + step >= 0 && index + step < visible.Count) MoveHome(card, visible[index + step]);
    }

    void MoveHome(HomeCard card, string target)
    {
        if (section != "local" || !SelectedCard(card.Key) || !SelectedCard(target) || !Order.Move(card.Key, target)) return;
        LayoutHome();
        RevealCard(card.Key);
        if (!SaveHome()) return;
        Footer.Text = UiLang.T("ホーム配置を変更  /  ", "HOME MOVED  /  ") + card.Key.ToUpperInvariant();
    }
}
