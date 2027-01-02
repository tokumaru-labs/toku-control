using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    // Follow exact names and creation times from the old root down, never row
    // positions. Do this BEFORE rebinding shared directories to their new parent.
    sealed class RefreshItems(DiskItem before,DiskItem after,DiskDelta? delta)
    {
        readonly Dictionary<DiskItem,DiskItem?> mapped=new() { [before]=after };
        readonly Dictionary<DiskItem,Dictionary<string,DiskItem>?> indexes=[];

        internal DiskItem? Match(DiskItem? old)
        {
            if (old==null) return null;
            if (mapped.TryGetValue(old,out var known)) return known;
            var trail=new Stack<DiskItem>();
            var item=old;
            while (!mapped.TryGetValue(item,out known))
            {
                if (item.Parent==null) return null;
                trail.Push(item);
                item=item.Parent;
            }
            while (trail.TryPop(out var child))
            {
                if (known!=null && known!=child.Parent)
                {
                    // Index large lists only on a second lookup in the same
                    // directory. Ctrl+A must not turn into a quadratic search.
                    var parent=known;
                    if (parent.Children.Count>64 && !indexes.TryAdd(parent,null))
                    {
                        var names=indexes[parent]??=parent.Children.ToDictionary(d=>d.Name,StringComparer.Ordinal);
                        known=names.GetValueOrDefault(child.Name);
                    }
                    else known=parent.Children.FirstOrDefault(d=>d.Name==child.Name);
                    if (known!=null && (known.Folder!=child.Folder || known.CreatedUtc!=child.CreatedUtc ||
                        delta?.Replaced(child)==true)) known=null;
                }
                else if (known!=null) known=child;
                mapped[child]=known;
            }
            return known;
        }
    }

    void ApplyRefresh(ByteCityPlan next,DiskDelta? delta=null,bool uninterrupted=false)
    {
        var items=new RefreshItems(snapshot!.Root,next.Source.Root,delta);
        var oldGrowth=city.Development;
        var oldScope=items.Match(area);
        var folder=current;
        while (items.Match(folder)==null && folder.Parent!=null) folder=folder.Parent;
        var target=items.Match(folder)??next.Source.Root;
        var backStack=history.Reverse().Select(items.Match).OfType<DiskItem>().ToArray();
        // Paths are suitable for navigation. They cannot identify action
        // targets after a monitoring gap, even if all timestamps match.
        bool keepTargets=delta?.Continuous??uninterrupted;
        DiskItem? ActionTarget(DiskItem? old)
        {
            if (!keepTargets || old==null || items.Match(old) is not { } match) return null;
            if (delta==null && (old.Bytes!=match.Bytes || old.WrittenUtc!=match.WrittenUtc)) return null;
            return match;
        }
        DiskItem[] members=keepTargets ? selection.Items.Select(ActionTarget).OfType<DiskItem>().ToArray() : [];
        var lead=ActionTarget(selection.Lead);
        var anchor=ActionTarget(selection.Anchor);
        var order=keepTargets ? lastOrder : Order.Contents;
        var lot=ActionTarget(chosen?.Item);
        var block=district?.Id;
        bool sameFolder=folder==current;
        var viewer=ConsoleWindow.Descendants<ScrollViewer>(listing).FirstOrDefault();
        double offset=sameFolder ? viewer?.VerticalOffset??0 : 0;
        var focused=listing.IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject element
            ? ItemsControl.ContainerFromElement(listing,element) as ListBoxItem : null;
        var row=ActionTarget(focused?.Content as DiskItem);

        // An initially empty folder displays the map even with the default
        // street preference. Keep that map visible when the first home appears.
        if (!CityVisible) streetMode=false;
        NoteUpdate(snapshot.Root,next.Source.Root);
        delta?.Commit();
        snapshot=next.Source;
        SetPlan(next,true);
        history.Clear();
        foreach (var last in backStack) history.Push(last);
        lastOrder=order;
        selection.Replace(members,lead,anchor);
        if (CityVisible)
        {
            if (lot!=null) chosen=next.Files.GetValueOrDefault(lot);
            if (block is int id) district=next.Blocks.GetValueOrDefault(id);
        }
        Navigate(target,true);
        if (offset!=0) viewer?.ScrollToVerticalOffset(offset);
        if (row?.Parent==current)
        {
            listing.UpdateLayout();
            syncing=true;
            try { (listing.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus(); }
            finally { syncing=false; }
        }
        if (!CityVisible && area==oldScope) city.GrowFrom(oldGrowth,delta!=null);
    }
}
