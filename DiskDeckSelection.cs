using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static TokuControl.UiLang;
using K=System.Windows.Input.Key;
using Choice=TokuControl.DiskShellMenu.Action;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    enum Order { Contents, Folders, Address, Size }
    sealed class CommanderList : ListBox
    {
        public CommanderList() { SelectionMode=SelectionMode.Extended; }
        public void Mark(DiskSelection selected,DiskItem folder)
        {
            if(selected.Count==0) { UnselectAll();return; }
            var local=selected.Items.Where(f=>f.Parent==folder).ToArray();
            if(local.Length==Items.Count) SelectAll();
            else SetSelectedItems(local);
        }
    }

    readonly DiskSelection selection=new();
    Order lastOrder;
    readonly DockPanel strip=new() { Background=Retro.Brush("#0B1830"),Margin=new Thickness(6,0,6,3),Height=29 };
    readonly TextBlock totals=Line("",Retro.Cyan,13);
    Button copySelected=null!,cutSelected=null!,trashSelected=null!,clearSelected=null!,reviewSelected=null!;
    static readonly Brush marked=Retro.Brush("#155C68"),markedBorder=Retro.Brush("#53F6D4");

    void SelectionTools()
    {
        reviewSelected=Small(T("選択一覧","LIST"),T("選択した全パスを確認","Review all selected paths"),()=>
        {
            if(selection.Count>0) new SelectionDialog(this,selection.Items.ToArray(),false).ShowDialog();
        });
        copySelected=Small(T("コピー","COPY"),"Ctrl+C",()=>ActOnSelection(Choice.Copy));
        cutSelected=Small(T("切り取り","CUT"),"Ctrl+X",()=>ActOnSelection(Choice.Cut));
        trashSelected=Small(T("ごみ箱へ…","RECYCLE…"),"Delete",()=>ActOnSelection(Choice.Recycle));
        trashSelected.Foreground=Retro.Amber;
        clearSelected=Small(T("解除","CLEAR"),"Esc",ClearSelection);
        var tools=Retro.Row(reviewSelected,copySelected,cutSelected,trashSelected,clearSelected);
        DockPanel.SetDock(tools,Dock.Right);strip.Children.Add(tools);strip.Children.Add(totals);
        DockPanel.SetDock(strip,Dock.Bottom);Layout.Children.Add(strip);
        PreviewKeyDown+=SelectionKey;
        street.Marked=selection.Items;
        street.Clear=ClearSelection;
    }

    void UpdateStrip()
    {
        strip.Visibility=snapshot==null?Visibility.Collapsed:Visibility.Visible;
        var first=selection.Lead;
        bool live=first!=null && first.Parent!=null && CanAct(first);
        copySelected.IsEnabled=cutSelected.IsEnabled=live;
        trashSelected.IsEnabled=live && snapshot?.ScanVolumeId!=null;
        reviewSelected.IsEnabled=clearSelected.IsEnabled=first!=null && !itemBusy;
        totals.Text=first==null?T("Ctrl  追加・解除    Shift  範囲選択    Ctrl+A  全選択",
            "Ctrl  Toggle    Shift  Range    Ctrl+A  Select all"):
            T($"{selection.Count:N0} 件選択   /   ",$"{selection.Count:N0} selected   /   ")+DiskItem.FormatBytes(selection.Bytes)+
            (selection.Count==1?"   "+first.Name:"");
        totals.ToolTip=first==null?totals.Text:selection.Count==1?first.FullPath:
            T("「選択一覧」で別の街区を含むすべての対象を確認できます。","LIST shows all selected paths across blocks.");
    }

    void RefreshMarks(bool mirror=true)
    {
        if (snapshot==null) return;
        if (mirror)
        {
            syncing=true;
            try { listing.Mark(selection,current); }
            finally { syncing=false; }
        }
        foreach(var b in tree.Children.OfType<Button>().Concat(legend.Children.OfType<Button>()))
        {
            var item=(DiskItem)b.Tag;
            bool selected=selection.Contains(item);
            b.BorderBrush=selected?markedBorder:item==current?Brushes.White:navy;
            b.Background=item==current?Retro.Cyan:selected?marked:navy;
            if(b.Content is DockPanel dock && dock.Children[0] is TextBlock mark)
                mark.Visibility=selected?Visibility.Visible:Visibility.Collapsed;
        }
        if(CityVisible)
        {
            HighlightLots();
            street.InvalidateVisual();
        }
        UpdateStrip();
    }

    void ClearSelection()
    {
        if(itemBusy || snapshot==null) return;
        selection.Clear(); firstItem=null;lastPick=null;
        if(CityVisible) ClearLotFocus();
        RefreshMarks();
    }

    // Changing a selection must not jump to another page just because the
    // last marked building was deselected. A gold marker always denotes a member.
    void ClearLotFocus()
    {
        chosen=null;
        beam.Children.Clear();
        street.FocusLot(null);
        PaintDetail();PeekLot(null);
    }

    IEnumerable<DiskItem> InOrder(Order order,bool visibleOnly=false) => order switch
    {
        Order.Folders=>visibleOnly?area.Directories.Skip(page*PageSize).Take(PageSize):area.Directories,
        Order.Size when plan!=null=>visibleOnly?skyRow.Children.OfType<Button>().Select(b=>(DiskItem)b.Tag):
            plan.Ranking.Select(l=>l.Item),
        Order.Address when plan!=null=>visibleOnly?plates.Children.OfType<Button>().Select(b=>(DiskItem)b.Tag):
            plan.Districts.SelectMany(d=>d.Lots.OrderBy(f=>f.Number)).Select(f=>f.Item),
        _=>current.Children
    };

    void ChooseItem(DiskItem item,Order order,ModifierKeys modifiers,bool revealRow=true)
    {
        if(snapshot==null || itemBusy || DiskTarget.RootOf(item)!=snapshot.Root) return;
        bool ctrl=modifiers.HasFlag(ModifierKeys.Control),shift=modifiers.HasFlag(ModifierKeys.Shift);
        firstItem=null;lastPick=null;
        if ((lastOrder==Order.Folders)!=(order==Order.Folders)
            || order==Order.Folders && (item.Parent!=area || selection.Anchor?.Parent!=area)
            || order is Order.Address or Order.Size && lastOrder==Order.Contents && selection.Items.Any(x=>x.Folder)
            || order==Order.Contents && item.Folder && selection.Items.Any(x=>x.Parent!=current))
            selection.Clear();
        lastOrder=order;
        if(item.Parent==null) {ClearSelection();return;}
        selection.Click(item,InOrder(order),ctrl,shift);
        if(selection.Contains(item) && !item.Folder && CityVisible)
            FocusFile(item,order==Order.Size,revealRow);
        else if(CityVisible && (chosen==null || !selection.Contains(chosen.Item))) ClearLotFocus();
        RefreshMarks();
    }

    void SelectAllHere(Order order)
    {
        var rows=InOrder(order,true).ToArray();
        firstItem=null;lastPick=null; lastOrder=order;
        selection.Replace(rows,rows.LastOrDefault(),rows.FirstOrDefault());
        if(CityVisible && (chosen==null || !selection.Contains(chosen.Item))) ClearLotFocus();
        RefreshMarks();
    }

    void FileGesture(DiskItem item,Order order)
    {
        var mods=Keyboard.Modifiers;
        ChooseItem(item,order,mods);
        if(mods==ModifierKeys.None && selection.Contains(item)) ArmFile(item);
    }

    void FolderGesture(DiskItem node)
    {
        if(itemBusy) return;
        var mods=Keyboard.Modifiers;
        if((mods&(ModifierKeys.Control|ModifierKeys.Shift))!=0)
        {
            ChooseItem(node,Order.Folders,mods);
            return;
        }
        Pick(node);
        if(CityVisible) ClearLotFocus();
        if(node.Parent!=null)
        {
            lastOrder=Order.Folders;
            selection.Replace([node],node,node);
            RefreshMarks();
        }
        else { selection.Clear(); RefreshMarks(); }
    }

    void SelectionKey(object sender,KeyEventArgs e)
    {
        if(itemBusy) {e.Handled=true;return;}
        if(snapshot==null || e.Handled || e.OriginalSource is TextBox || path.IsKeyboardFocusWithin) return;
        var mods=Keyboard.Modifiers;
        if(e.Key==K.Escape && request==null && mods==ModifierKeys.None && selection.Count>0)
        { e.Handled=true;ClearSelection();return; }
        if(mods==ModifierKeys.Control && e.Key==K.A)
        {
            e.Handled=true;
            if(e.IsRepeat || itemBusy) return;
            var order=listing.IsKeyboardFocusWithin?Order.Contents:
                tree.IsKeyboardFocusWithin || legend.IsKeyboardFocusWithin?Order.Folders:
                skyRow.IsKeyboardFocusWithin?Order.Size:street.IsKeyboardFocusWithin || plates.IsKeyboardFocusWithin?Order.Address:
                lastOrder;
            SelectAllHere(order);
            return;
        }
        var action=(e.Key,mods) switch
        {
            (K.C,ModifierKeys.Control)=>Choice.Copy,
            (K.X,ModifierKeys.Control)=>Choice.Cut,
            (K.Delete,ModifierKeys.None)=>Choice.Recycle,
            _=>Choice.Cancel
        };
        if(action!=Choice.Cancel)
        {
            e.Handled=true;
            if(!e.IsRepeat) ActOnSelection(action);
        }
    }

    void ActOnSelection(Choice choice)
    {
        if(selection.Lead is { } item && selection.Contains(item))
            RunItem(item,choice);
    }

    void WireContents()
    {
        // Keep the list readable when focus is on a map or a toolbar button.
        if(!SystemParameters.HighContrast)
            listing.ItemContainerStyle=(Style)System.Windows.Markup.XamlReader.Parse("""
                <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListBoxItem">
                  <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
                  <Setter Property="Background" Value="Transparent"/>
                  <Setter Property="BorderBrush" Value="Transparent"/>
                  <Setter Property="Template">
                    <Setter.Value>
                      <ControlTemplate TargetType="ListBoxItem">
                        <Border Padding="3,0" BorderThickness="2,0,1,0" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}">
                          <ContentPresenter/>
                        </Border>
                      </ControlTemplate>
                    </Setter.Value>
                  </Setter>
                  <Style.Triggers>
                    <Trigger Property="IsMouseOver" Value="True"><Setter Property="Background" Value="#143451"/></Trigger>
                    <Trigger Property="IsSelected" Value="True">
                      <Setter Property="Background" Value="#155C68"/><Setter Property="BorderBrush" Value="#53F6D4"/>
                    </Trigger>
                    <Trigger Property="IsKeyboardFocused" Value="True"><Setter Property="BorderBrush" Value="#FFDC70"/></Trigger>
                  </Style.Triggers>
                </Style>
                """);
        ListBoxItem? Row(object source) => source is DependencyObject origin ?
            ItemsControl.ContainerFromElement(listing,origin) as ListBoxItem:null;
        void FocusRow(ListBoxItem? row)
        {
            syncing=true;
            try { row?.Focus(); }
            finally { syncing=false; }
        }
        listing.SelectionChanged+=(_,e)=>
        {
            if(syncing || snapshot==null || itemBusy) return;
            var rows=listing.SelectedItems.Cast<DiskItem>().ToArray();
            var lead=e.AddedItems.OfType<DiskItem>().LastOrDefault()??rows.LastOrDefault();
            lastOrder=Order.Contents;
            selection.Replace(rows,lead,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?selection.Anchor:lead);
            if(CityVisible && lead is { Folder:false }) FocusFile(lead,false,false);
            else if(CityVisible) ClearLotFocus();
            RefreshMarks(false);
        };
        listing.PreviewMouseLeftButtonDown+=(_,e)=>
        {
            var row=Row(e.OriginalSource);
            if(row?.Content is not DiskItem item)
            {
                if(e.OriginalSource is DependencyObject d && !InsideScrollBar(d) && Keyboard.Modifiers==ModifierKeys.None)
                    ClearSelection();
                return;
            }
            e.Handled=true; FocusRow(row);
            var mods=Keyboard.Modifiers;
            ChooseItem(item,Order.Contents,mods,false);
            if(mods==ModifierKeys.None) ArmFile(item);
        };
        listing.PreviewMouseRightButtonDown+=(_,e)=>
        {
            if(Row(e.OriginalSource)?.Content is not DiskItem item) return;
            e.Handled=true; RightPick(item,null);
        };
        listing.PreviewMouseRightButtonUp+=(_,e)=>
        {
            var row=Row(e.OriginalSource);
            if(row?.Content is not DiskItem item) return;
            e.Handled=true;
            if(rightPress==item)
            {
                FocusRow(row);
                if(selection.Contains(item)) RefreshMarks();
            }
            RightPick(item,listing.PointToScreen(e.GetPosition(listing)));
        };
        listing.PreviewKeyDown+=(_,e)=>
        {
            var focus=Row(e.OriginalSource)?.Content as DiskItem;
            if(focus!=null && (Keyboard.Modifiers & ModifierKeys.Alt)==0 && e.Key is K.Up or K.Down or K.Home or K.End)
            {
                int i=current.Children.IndexOf(focus);
                if(i<0) return;
                int dest=e.Key switch {K.Home=>0,K.End=>current.Children.Count-1,K.Up=>i-1,_=>i+1};
                e.Handled=true;
                if(dest<0 || dest>=current.Children.Count) return;
                var item=current.Children[dest];
                listing.ScrollIntoView(item);listing.UpdateLayout();
                FocusRow(listing.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem);
                if(Keyboard.Modifiers!=ModifierKeys.Control) ChooseItem(item,Order.Contents,Keyboard.Modifiers,false);
                else RefreshMarks();
                return;
            }
            if(focus!=null && e.Key==K.Space && Keyboard.Modifiers==ModifierKeys.Control)
            { e.Handled=true;if(!e.IsRepeat) ChooseItem(focus,Order.Contents,ModifierKeys.Control,false);return; }
            var target=CommandTarget(focus);
            if(target==null || target.Parent!=current) return;
            if(e.Key==K.Enter && target.Folder && Keyboard.Modifiers==ModifierKeys.None)
            { e.Handled=true; SelectFolder(target); return; }
            ItemKey(target,listing,e);
        };
    }

    DiskItem? CommandTarget(DiskItem? focus) =>
        focus!=null && selection.Contains(focus)?focus:selection.Lead;

    static bool InsideScrollBar(DependencyObject d)
    {
        for(DependencyObject? p=d;p is Visual;p=VisualTreeHelper.GetParent(p)) if(p is ScrollBar)return true;
        return false;
    }
}

// Scrollable even for large selections. No implicit approval via Enter or Escape.
internal sealed class SelectionDialog : Window
{
    internal readonly Button CancelAction;
    internal readonly Button? RecycleAction;
    internal readonly ListBox Paths;
    internal SelectionDialog(Window owner,DiskItem[] targets,bool recycle)
    {
        Owner=owner;
        Title="GCM-90   /   "+T("選択一覧","SELECTION");
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        ShowInTaskbar=false;FontFamily=owner.FontFamily;Background=Retro.Background;
        Width=Math.Min(760,owner.ActualWidth-24); Height=Math.Min(500,owner.ActualHeight-24);
        MinWidth=460;MinHeight=330;
        var main=new DockPanel {Margin=new Thickness(10)};
        var summary=Retro.Label(T($"{targets.Length:N0} 件選択   /   ",$"{targets.Length:N0} selected   /   ")+
            DiskItem.FormatBytes(targets.Sum(i=>i.Bytes)),Retro.Cyan,17);
        DockPanel.SetDock(summary,Dock.Top);main.Children.Add(summary);
        if(recycle)
        {
            var warning=Retro.Label(T("以下の項目をすべてごみ箱へ移動します。","Move all items below to the Recycle Bin?")+
                (targets.Any(i=>i.Folder)?T("\nフォルダー全体が対象です。解析で除外した項目や追加分も含みます。",
                    "\nEntire folders are included, even skipped or newly added files."):"")+
                T("\nWindows から完全削除を提案された場合はキャンセルしてください。",
                  "\nCancel if Windows proposes permanent deletion."),Retro.Amber,13);
            DockPanel.SetDock(warning,Dock.Top); main.Children.Add(warning);
        }
        var buttons=Retro.Row();buttons.HorizontalAlignment=HorizontalAlignment.Right;
        CancelAction=Retro.Button(recycle?T("キャンセル","CANCEL"):T("閉じる","CLOSE"),"Esc",()=>DialogResult=false);
        CancelAction.IsCancel=true;CancelAction.IsDefault=true;
        if(recycle)
        {
            RecycleAction=Retro.Button(T($"{targets.Length:N0} 件をごみ箱へ",$"Recycle {targets.Length:N0} items"),
                T("一覧の全項目が対象です","Applies to every listed item"),()=>DialogResult=true);
            RecycleAction.Foreground=Retro.Amber;
            buttons.Children.Add(RecycleAction);
        }
        buttons.Children.Add(CancelAction);
        DockPanel.SetDock(buttons,Dock.Bottom);main.Children.Add(buttons);
        Paths=new ListBox { Background=Retro.Panel,Foreground=Retro.Text,BorderBrush=Retro.Border,
            Margin=new Thickness(2,8,2,8),FontSize=13,Focusable=false,
            ItemsSource=targets.Select(i=>(i.Folder?"[DIR]  ":"[FILE] ")+i.FullPath).ToArray() };
        // The confirmation lists the fixed batch. No editable sub-selection.
        var rowStyle=new Style(typeof(ListBoxItem));
        rowStyle.Setters.Add(new Setter(UIElement.IsHitTestVisibleProperty,false));
        rowStyle.Setters.Add(new Setter(FocusableProperty,false));
        Paths.ItemContainerStyle=rowStyle;
        ScrollViewer.SetHorizontalScrollBarVisibility(Paths,ScrollBarVisibility.Auto);
        main.Children.Add(Paths);Content=main;
        Loaded+=(_,_)=>CancelAction.Focus();
    }
}
