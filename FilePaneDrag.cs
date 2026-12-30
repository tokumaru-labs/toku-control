using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TokuControl;

internal sealed class FileRows : DataGrid
{
    // Select the current view order in one change, including rows not yet realized.
    public void SelectRange(int anchor, int end)
    {
        int first = Math.Min(anchor, end), last = Math.Min(Items.Count - 1, Math.Max(anchor, end));
        var wanted = Enumerable.Range(first, last - first + 1).Select(i => Items[i]).ToHashSet();
        BeginUpdateSelectedItems();
        try
        {
            foreach (var item in SelectedItems.Cast<object>().ToArray())
                if (!wanted.Remove(item)) SelectedItems.Remove(item);
            foreach (var item in wanted) SelectedItems.Add(item);
        }
        finally { EndUpdateSelectedItems(); }
    }
}

internal partial class FilePane
{
    readonly DispatcherTimer dragScroll = new() { Interval = TimeSpan.FromMilliseconds(70) };
    Point dragStart;
    int dragAnchor = -1, dragEnd = -1;

    void EnableDragSelection()
    {
        SelectionSurface.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!Ready || deck.Busy || e.ClickCount != 1 || Keyboard.Modifiers != ModifierKeys.None) return;
            var point = e.GetPosition(Rows);
            if (point.Y < Rows.ColumnHeaderHeight) return;
            for (var d = e.OriginalSource as Visual; d != null && d != Rows; d = VisualTreeHelper.GetParent(d) as Visual)
                if (d is ScrollBar or DataGridColumnHeader) return;
            if (BeginDrag(point))
            {
                // There is no DataGridCell to take capture below the final row.
                Rows.Focus();
                Rows.UnselectAll();
                if (!SelectionSurface.CaptureMouse()) EndDrag();
                e.Handled = true;
            }
            // On a row, let DataGrid establish keyboard focus and its normal Shift anchor.
        };
        SelectionSurface.PreviewMouseMove += (_, e) =>
        {
            if (dragAnchor < 0) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
            var point = e.GetPosition(Rows);
            if (!SelectionSurface.IsMouseCaptured && PastThreshold(point) && !SelectionSurface.CaptureMouse())
            {
                EndDrag();
                return;
            }
            e.Handled = ExtendDrag(point);
        };
        SelectionSurface.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (dragAnchor < 0) return;
            if (SelectionSurface.IsMouseCaptured) { ExtendDrag(e.GetPosition(Rows)); e.Handled = true; }
            EndDrag();
        };
        SelectionSurface.LostMouseCapture += (_, _) => { if (!SelectionSurface.IsMouseCaptureWithin) EndDrag(); };
        SelectionSurface.Unloaded += (_, _) => EndDrag();
        dragScroll.Tick += (_, _) =>
        {
            if (Mouse.LeftButton != MouseButtonState.Pressed || !SelectionSurface.IsMouseCaptured) { EndDrag(); return; }
            var point = Mouse.GetPosition(Rows);
            int next = dragEnd + (point.Y < Rows.ColumnHeaderHeight ? -1 : 1);
            if (next >= 0 && next < Rows.Items.Count)
            {
                Rows.ScrollIntoView(Rows.Items[next]);
                Rows.UpdateLayout();
            }
            ExtendDrag(point);
        };
    }

    // Items.Count represents the empty space below the list, never a file.
    int RowAt(double y)
    {
        double at = Math.Clamp(y, Rows.ColumnHeaderHeight + 1, Rows.ActualHeight - 1);
        var hit = Rows.InputHitTest(new Point(8, at));
        if (hit is DependencyObject d && ItemsControl.ContainerFromElement(Rows, d) is DataGridRow row)
            return row.GetIndex();
        // A hit-test miss while rows are being recycled must not select all remaining files.
        if (Rows.ItemContainerGenerator.ContainerFromIndex(Rows.Items.Count - 1) is DataGridRow last &&
            at >= last.TranslatePoint(new Point(0, last.ActualHeight), Rows).Y) return Rows.Items.Count;
        return -1;
    }

    bool PastThreshold(Point point) => Math.Abs(point.Y - dragStart.Y) >= SystemParameters.MinimumVerticalDragDistance ||
        Math.Abs(point.X - dragStart.X) >= SystemParameters.MinimumHorizontalDragDistance;

    internal bool BeginDrag(Point point)
    {
        EndDrag();
        if (Rows.Items.Count == 0 || Rows.ActualHeight <= Rows.ColumnHeaderHeight + 2) return false;
        dragStart = point;
        dragAnchor = RowAt(point.Y);
        return dragAnchor == Rows.Items.Count;
    }

    internal bool ExtendDrag(Point point)
    {
        if (dragAnchor < 0 || Rows.ActualHeight <= Rows.ColumnHeaderHeight + 2) return false;
        if (dragEnd < 0 && !PastThreshold(point)) return false;
        int end = RowAt(point.Y);
        if (end < 0) return false;
        if (end != dragEnd)
        {
            dragEnd = end;
            Rows.SelectRange(dragAnchor, end);
        }
        var rect = new Rect(dragStart, new Point(Math.Clamp(point.X, 0, Rows.ActualWidth),
            Math.Clamp(point.Y, Rows.ColumnHeaderHeight, Rows.ActualHeight)));
        SelectionBand.Margin = new Thickness(rect.Left, rect.Top, 0, 0);
        SelectionBand.Width = Math.Max(2, rect.Width);
        SelectionBand.Height = Math.Max(2, rect.Height);
        SelectionBand.Visibility = Visibility.Visible;
        dragScroll.IsEnabled = point.Y < Rows.ColumnHeaderHeight || point.Y >= Rows.ActualHeight;
        return true;
    }

    internal void EndDrag()
    {
        dragAnchor = dragEnd = -1;
        dragScroll.Stop();
        SelectionBand.Visibility = Visibility.Collapsed;
        if (SelectionSurface.IsMouseCaptured) SelectionSurface.ReleaseMouseCapture();
    }
}
