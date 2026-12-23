using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using static TokuControl.UiLang;
using Choice=TokuControl.DiskShellMenu.Action;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    internal Task PendingBatch { get; private set; }=Task.CompletedTask;
    UIElement? batchFocus;
    void SetBatchBusy(bool busy)
    {
        if(busy) { itemBusy=true;batchFocus=Keyboard.FocusedElement as UIElement; }
        main.IsEnabled=commands.IsEnabled=!busy;
        if(!busy)
        {
            if(!closed && batchFocus is { IsVisible:true, IsEnabled:true }) batchFocus.Focus();
            batchFocus=null;itemBusy=false;
        }
        if(closed) return;
        UpdateBinButton();
        if(busy) UpdateStrip();
        else RefreshMarks();
    }

    // Keep a fixed set while the menu or confirmation is visible. A rescan,
    // changed volume, missing file or selection change cancels the whole request.
    async Task RunBatch(DiskSnapshot shot,DiskItem context,Choice choice,Point? menuAt)
    {
        var targets=selection.Targets(context);
        if(targets.Length<2 || !CanAct(context)) return;
        int revision=selection.Revision;
        bool rescan=false;
        bool Same() => !closed && ReferenceEquals(snapshot,shot) && selection.Revision==revision &&
            request==null && !handlingBin && !opening;
        async Task<DeckItem[]> ReadAll()
        {
            if(!Same()) throw DiskTarget.Changed();
            var files=await Task.Run(()=>
            {
                if (shot.ScanVolumeId!=null && ScanVolume(shot.Root.Name)!=shot.ScanVolumeId) throw DiskTarget.Changed();
                return DiskSelection.Validate(shot,targets,DiskTarget.Read);
            });
            if(!Same() || shot.ScanVolumeId!=null && ScanVolume(shot.Root.Name)!=shot.ScanVolumeId) throw DiskTarget.Changed();
            return files;
        }

        SetBatchBusy(true);
        try
        {
            var root=Path.GetPathRoot(shot.Root.Name)!;
            bool recycle=shot.ScanVolumeId!=null && new DriveInfo(root).DriveType==DriveType.Fixed;
            bool sameFolder=targets.All(t=>t.Parent==context.Parent);
            if(menuAt is Point screen)
                choice=DiskShellMenu.ShowBatch(this,screen,targets.Length,recycle,sameFolder);
            if(choice==Choice.Cancel || !Same()) return;
            if(choice==Choice.Recycle)
            {
                if(!recycle) throw new IOException(T("この場所ではごみ箱へ移動できません。","Cannot recycle this location."));
                if(new SelectionDialog(this,targets,true).ShowDialog()!=true || !Same()) return;
            }
            Footer.Text=T($"{targets.Length:N0} 件を確認中…",$"Checking {targets.Length:N0} items…");
            var files=await ReadAll();
            switch(choice)
            {
                case Choice.Cut:
                case Choice.Copy:
                    DiskShellMenu.ToClipboard(files.Select(f=>f.Path).ToArray(),choice==Choice.Cut);
                    Footer.Text=(choice==Choice.Cut?T("切り取り","Cut"):T("コピー","Copied"))+
                        T($"   /   {files.Length:N0} 件   /   エクスプローラーで Ctrl+V",
                            $"   /   {files.Length:N0} items   /   Ctrl+V in Explorer");
                    break;
                case Choice.Recycle:
                    rescan=true;
                    FileDeckIO.Recycle(files,new WindowInteropHelper(this).Handle);
                    break;
                case Choice.Locate:
                    if(sameFolder) DiskShellMenu.LocateGroup(context.Parent!.FullPath,files);
                    else DiskShellMenu.Locate(context.FullPath);
                    ShowState();break;
            }
        }
        catch(Exception ex)
        {
            if(!closed)
            {
                Footer.Text=T("処理を中止しました。再解析して内容を確認してください。","Stopped. Rescan and check the files.");
                MessageBox.Show(this,ex.Message,"GCM-90  /  DISK DECK",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
        finally
        {
            SetBatchBusy(false);
            if(rescan && Same())
            {
                ClearSelection();
                PendingScan=Load(shot.Root.Name);
            }
        }
    }
}
