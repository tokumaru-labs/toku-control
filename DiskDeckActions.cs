using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using static TokuControl.UiLang;
using K = System.Windows.Input.Key;
using Choice = TokuControl.DiskShellMenu.Action;

namespace TokuControl;

internal static class DiskTarget
{
    internal static DiskItem RootOf(DiskItem item)
    {
        while (item.Parent != null) item=item.Parent;
        return item;
    }

    internal static bool IsLive(DiskSnapshot? shot, DiskItem item, bool readOnly, bool busy) =>
        !readOnly && !busy && shot is { Demo:false } && RootOf(item)==shot.Root;

    internal static Choice Default(DeckItem item) => item.Folder ? Choice.Open :
        FileDeckPreview.Picture(item.Kind) ? Choice.Preview : Choice.Associated;

    // The user acts on a snapshot object, never a row index, label or hover.
    // Re-check parent directories and metadata both before and after a modal UI.
    internal static DeckItem Read(DiskItem item)
    {
        var path=item.FullPath;
        if (!DiskSnapshot.CanOpen(item.Parent?.FullPath ?? path)) throw Changed();
        if (item.Parent != null && FileDeckIO.Child(item.Parent.FullPath,item.Name)!=path) throw Changed();
        FileSystemInfo info = item.Folder ? new DirectoryInfo(path) : new FileInfo(path);
        const FileAttributes refuse=FileAttributes.Offline | FileAttributes.ReparsePoint | (FileAttributes)(0x40000|0x400000);
        if (!info.Exists || (info.Attributes & refuse)!=0 || info.Attributes.HasFlag(FileAttributes.Directory)!=item.Folder ||
            (item.CreatedUtc != default && item.CreatedUtc != info.CreationTimeUtc) ||
            (item.WrittenUtc != default && item.WrittenUtc != info.LastWriteTimeUtc) ||
            info is FileInfo file && file.Length != item.Bytes) throw Changed();
        return new(path,item.Name,item.Folder,item.Bytes,info.LastWriteTime);
    }

    internal static IOException Changed() => new(T("解析後に項目が変わったか、利用できません。再解析してください。",
        "The item changed or is unavailable. Rescan and try again."));
}

internal sealed partial class DiskDeckWindow
{
    bool itemBusy;
    DiskItem? firstItem,rightPress;
    bool CanAct(DiskItem item) => DiskTarget.IsLive(snapshot,item,recycleBin==null,
        closed || itemBusy || request!=null || opening || handlingBin);

    void ArmFile(DiskItem item) => firstItem=item;

    DeckItem VerifiedItem(DiskSnapshot shot,DiskItem item)
    {
        if (DiskTarget.RootOf(item)!=shot.Root ||
            shot.ScanVolumeId!=null && shot.ScanVolumeId!=ScanVolume(shot.Root.Name)) throw DiskTarget.Changed();
        return DiskTarget.Read(item);
    }

    void RightPick(DiskItem item,Point? screen)
    {
        if (screen==null) { rightPress=item; return; }
        var pressed=rightPress;
        rightPress=null;
        if (pressed==item) ItemMenu(item,screen.Value);
    }

    void AttachActions(FrameworkElement control, DiskItem item)
    {
        control.PreviewMouseRightButtonDown+=(_,_)=>RightPick(item,null);
        control.PreviewMouseRightButtonUp += (_,e) =>
        {
            e.Handled=true;
            if(rightPress==item) control.Focus();
            RightPick(item,control.PointToScreen(e.GetPosition(control)));
        };
        control.PreviewKeyDown += (_,e) => ItemKey(item,control,e);
    }

    void ItemKey(DiskItem item, FrameworkElement row, KeyEventArgs e)
    {
        if (e.IsRepeat) return;
        var mods=Keyboard.Modifiers;
        if (e.Key==K.Apps || (mods==ModifierKeys.Shift && e.Key==K.F10))
        {
            e.Handled=true;
            ItemMenu(item,row.PointToScreen(new Point(8,row.ActualHeight/2)));
            return;
        }
        Choice action = (e.Key,mods) switch
        {
            (K.F3,ModifierKeys.None) when !item.Folder => Choice.Preview,
            (K.Enter,ModifierKeys.None) when !item.Folder => Choice.Open,
            _ => Choice.Cancel
        };
        if (action==Choice.Cancel) return;
        e.Handled=true;
        RunItem(item,action);
    }

    void ItemMenu(DiskItem item,Point screen)
    {
        firstItem=null; lastPick=null;
        if(itemBusy || snapshot==null || DiskTarget.RootOf(item)!=snapshot.Root) return;
        if(!selection.Contains(item))
            ChooseItem(item,item.Parent==current?Order.Contents:item.Folder?Order.Folders:Order.Address,ModifierKeys.None);
        if(CanAct(item)) RunItem(item,Choice.Cancel,screen);
    }

    void RunItem(DiskItem item,Choice choice,Point? menuAt=null)
    {
        if (!CanAct(item) || snapshot is not { } shot) return;
        if(selection.Count>1 && selection.Contains(item) &&
            (menuAt!=null || choice is Choice.Copy or Choice.Cut or Choice.Recycle))
        {
            PendingBatch=RunBatch(shot,item,choice,menuAt);
            return;
        }
        bool StillHere() => !closed && snapshot==shot && request==null && !handlingBin && !opening;
        DeckItem ReadAgain()
        {
            if (!StillHere()) throw DiskTarget.Changed();
            return VerifiedItem(shot,item);
        }
        bool Confirm(string message) => MessageBox.Show(this,message,"GCM-90  /  DISK DECK",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)==MessageBoxResult.Yes;
        bool rescan=false;
        itemBusy=true; UpdateBinButton();UpdateStrip();
        try
        {
            var file=ReadAgain();
            var root=Path.GetPathRoot(file.Path)!;
            bool recycle=item.Parent!=null && shot.ScanVolumeId!=null && new DriveInfo(root).DriveType==DriveType.Fixed;
            if (menuAt is Point at)
            {
                if (item.Parent==null)
                {
                    // Never offer shell maintenance actions for an entire drive.
                    var menu = new ContextMenu();
                    var locate=new MenuItem { Header=T("エクスプローラーで開く","Open in File Explorer") };
                    locate.Click+=(_,_)=>RunItem(item,Choice.Locate);
                    menu.Items.Add(locate); menu.PlacementTarget=this;
                    menu.IsOpen=true; return;
                }
                choice=DiskShellMenu.Show(this,at,file,()=> StillHere() && ReadAgain().Path==file.Path,recycle);
            }
            if (choice==Choice.Open && !file.Folder) choice=DiskTarget.Default(file);
            switch(choice)
            {
                case Choice.Open:
                    if (item!=current) SelectFolder(item);
                    PendingReveal=Reveal();
                    break;
                case Choice.Preview:
                    if (FileDeckPreview.Supports(file)) PreviewItem(file,item);
                    else Footer.Text=T("この形式は既定のアプリで開けます。","Open this type in its default application.");
                    break;
                case Choice.Associated:
                    FileDeckIO.OpenAssociated(file.Path,Confirm,start=>
                    {
                        ReadAgain();
                        Process.Start(start)?.Dispose();
                    });
                    break;
                case Choice.Locate:
                    if (file.Folder) Process.Start(FileDeckIO.Explorer(file.Path))?.Dispose();
                    else DiskShellMenu.Locate(file.Path);
                    break;
                case Choice.Cut:
                case Choice.Copy:
                    if (item.Parent==null) return;
                    DiskShellMenu.ToClipboard([file.Path],choice==Choice.Cut);
                    Footer.Text=(choice==Choice.Cut?T("切り取り","Cut"):T("コピー","Copied"))+"   /   "+file.Name;
                    break;
                case Choice.Recycle:
                    if (!recycle)
                        throw new IOException(T("この場所ではごみ箱への移動はできません。","Cannot recycle this location."));
                    if (!Confirm(T("次の項目をごみ箱へ移動しますか？","Move this item to the Recycle Bin?")+
                        "\n\n"+file.Path+"\n"+(file.Folder?
                            T("未解析の項目や追加された項目も含め、フォルダー全体が対象です。",
                            "This affects the entire folder, including skipped and newly added items."):item.Size)+"\n\n"+
                        T("Windows が完全な削除を提案した場合はキャンセルしてください。","Cancel if Windows proposes permanent deletion."))) return;
                    var checkedItem=ReadAgain();
                    rescan=true;
                    FileDeckIO.Recycle([checkedItem],new WindowInteropHelper(this).Handle);
                    break;
                case Choice.Refresh: rescan=true; break;
            }
        }
        catch (Exception ex)
        {
            if (!closed) MessageBox.Show(this,ex.Message,"GCM-90  /  DISK DECK",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        finally
        {
            itemBusy=false;
            if (!closed)
            {
                UpdateBinButton();UpdateStrip();
                if (rescan && StillHere()) PendingScan=Load(shot.Root.Name);
            }
        }
    }

    void PreviewItem(DeckItem file,DiskItem item)
    {
        var view=new DeckPreviewPane(automatic:false);
        var window=new RetroWindow("view","BYTE CITY   /   "+file.Name,
            Math.Min(980,ActualWidth-20),Math.Min(760,ActualHeight-20))
            { Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner };
        bool external=false;
        var open=Retro.Button(T("既定のアプリで開く","Open in default app"),file.Path,
            ()=> { external=true;window.Close(); });
        open.HorizontalAlignment=HorizontalAlignment.Right;
        DockPanel.SetDock(open,Dock.Bottom); window.Layout.Children.Add(open);
        window.Layout.Children.Add(view);
        window.Footer.Text=T("ESC  閉じる","ESC  Close");
        window.Closed+=(_,_)=>view.Stop();
        window.PreviewKeyDown+=(_,e)=>
        {
            if (file.Kind!="PDF" || e.Key is not (K.Left or K.Right)) return;
            view.Move(e.Key==K.Left?-1:1); e.Handled=true;
        };
        view.Select(file,1);
        window.ShowDialog();
        if (external && !closed) Dispatcher.InvokeAsync(()=>RunItem(item,Choice.Associated));
    }
}
