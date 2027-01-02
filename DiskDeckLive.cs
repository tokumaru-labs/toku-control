using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static TokuControl.UiLang;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    readonly DispatcherTimer liveTimer=new(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(100) };
    DiskWatch? liveWatch;
    CancellationTokenSource? liveReading;
    Button liveToggle=null!;
    readonly TextBlock liveNote=Line("",Retro.Cyan);
    bool liveEnabled=true,choosingFolder;
    long nextRead,holdViewUntil;

    void BuildLive()
    {
        liveToggle=Small("LIVE ON","",ToggleLive);
        liveToggle.Width=78;
        DockPanel.SetDock(liveToggle,Dock.Left);
        usage.Children.Add(liveToggle);
        liveNote.MaxWidth=245;
        liveNote.Margin=new Thickness(6,4,10,4);
        usage.SizeChanged+=(_,_)=>liveNote.Visibility=usage.ActualWidth>=960 ? Visibility.Visible : Visibility.Collapsed;
        liveTimer.Tick+=(_,_)=>CheckLive();
        // A second press must never hit a building which moved under the mouse.
        PreviewMouseDown+=(_,_)=>holdViewUntil=Environment.TickCount64+550;
    }

    void UpdateLiveButton()
    {
        if (liveToggle==null || snapshot is not { Demo:false }) return;
        liveToggle.IsEnabled=request==null;
        bool failed=liveEnabled && liveWatch==null;
        string state=!liveEnabled ? "LIVE OFF" : failed ? "LIVE !" : liveReading!=null ? "LIVE …" : "LIVE ON";
        liveToggle.Content=state;
        liveToggle.Foreground=failed ? Retro.Amber : liveEnabled ? Retro.Green : pale;
        var help=!liveEnabled ? T("再開すると停止中の変更を反映し、誤操作を防ぐため選択を解除します。",
            "Resume and catch up. Selections are cleared to avoid acting on replacements.") :
            failed ? T("自動更新を停止しました。前回の結果を表示中です。クリックで再接続します。",
                "Live updates stopped. Showing the previous scan. Click to reconnect.") :
            T("追加・削除・名前・サイズの変更をまとめて反映します。クリックで停止します。",
              "Updates additions, removals, renames and sizes in batches. Click to pause.");
        liveToggle.ToolTip=help+"\n"+snapshot.Root.Name+"\n"+liveNote.ToolTip;
        AutomationProperties.SetName(liveToggle,state+"  "+help);
    }

    void NoteUpdate(DiskItem? before=null,DiskItem? after=null)
    {
        var stamp=T("更新 ","Updated ")+DateTime.Now.ToString("HH:mm:ss");
        long files=(after?.Files??0)-(before?.Files??0);
        long bytes=(after?.Bytes??0)-(before?.Bytes??0);
        var parts=new List<string> { stamp };
        if (files!=0) parts.Add((files>0 ? "+" : "")+files.ToString("N0")+T("件"," files"));
        if (bytes!=0) parts.Add((bytes>0 ? "+" : "-")+DiskItem.FormatBytes(Math.Abs(bytes)));
        liveNote.Text=string.Join("  ",parts);
        liveNote.Foreground=(files!=0 ? files : bytes) switch { <0=>Retro.Amber, >0=>Retro.Green, _=>pale };
        liveNote.ToolTip=liveNote.Text+"\n"+T("解析範囲全体の前回からの増減","Net change across the scan since the previous update");
    }

    void ToggleLive()
    {
        if (request!=null || itemBusy || opening || handlingBin || closed || snapshot is not { Demo:false } shot) return;
        if (liveWatch==null)
        {
            liveEnabled=true;
            PendingScan=Load(shot.Root.Name);
        }
        else
        {
            liveEnabled=false;
            StopLive();
            UpdateLiveButton();
        }
    }

    void PauseLive()
    {
        liveTimer.Stop();
        if (liveReading==null) return;
        liveReading.Cancel();
        // If the manual scan is cancelled, reconcile the old watch as well.
        liveWatch?.Recover();
    }

    void StopLive()
    {
        liveTimer.Stop();
        liveReading?.Cancel();
        liveWatch?.Dispose();
        liveWatch=null;
    }

    void AttachLive(DiskWatch? watch)
    {
        StopLive();
        nextRead=0;
        liveWatch=watch;
        watch?.Connect(source=>Dispatcher.InvokeAsync(()=>
        {
            if (source==liveWatch) ResumeLive();
        },DispatcherPriority.Background));
    }

    void ResumeLive()
    {
        if (!closed && request==null && liveReading==null && liveWatch is { Pending:true }) liveTimer.Start();
    }

    bool HoldView => choosingFolder || itemBusy || opening || handlingBin || OwnedWindows.Count!=0 ||
        Mouse.Captured!=null || (IsMouseOver && (Mouse.LeftButton==MouseButtonState.Pressed ||
        Mouse.RightButton==MouseButtonState.Pressed)) || Environment.TickCount64<holdViewUntil;

    void CheckLive()
    {
        if (liveWatch is not { } watch || closed || request!=null || liveReading!=null ||
            snapshot is not { Demo:false } || plan==null)
        { liveTimer.Stop(); return; }
        if (watch.Failed)
        {
            StopLive();
            UpdateLiveButton();
            return;
        }
        if (HoldView || Environment.TickCount64<nextRead || watch.Take() is not { } changes) return;
        liveTimer.Stop();
        _=RefreshLive(watch,plan,changes);
    }

    async Task RefreshLive(DiskWatch watch,ByteCityPlan before,DiskChanges changes)
    {
        using var read=liveReading=new CancellationTokenSource();
        UpdateLiveButton();
        var source=before.Source;
        var delta=new DiskDelta(source.Root,changes);
        long start=Environment.TickCount64;
        try
        {
            var next=await Task.Run(()=>
            {
                string path=source.Root.Name;
                void ValidateVolume()
                {
                    if (source.ScanVolumeId!=null && ScanVolume(path)!=source.ScanVolumeId)
                        throw DiskTarget.Changed();
                }
                ValidateVolume();
                var shot=DiskSnapshot.Scan(path,read.Token,null,delta:delta) with { ScanVolumeId=source.ScanVolumeId };
                if (shot.Root.CreatedUtc!=source.Root.CreatedUtc) throw DiskTarget.Changed();
                ValidateVolume();
                if (delta.Unchanged) return null;
                return new ByteCityPlan(shot,before,read.Token,delta);
            },read.Token);
            // Read access never freezes the view. Publish once the latest
            // navigation, selection, menu or Shell operation has settled.
            long elapsed=Environment.TickCount64-start;
            while (HoldView) await Task.Delay(100,read.Token);
            read.Token.ThrowIfCancellationRequested();
            if (closed || liveWatch!=watch || watch.Failed || request!=null || plan!=before) return;
            if (next==null) delta.Commit();
            else ApplyRefresh(next,delta);
            nextRead=Environment.TickCount64+Math.Clamp(elapsed*2,400,10000);
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or OverflowException or NotSupportedException)
        {
            if (watch==liveWatch && !read.IsCancellationRequested) StopLive();
        }
        finally
        {
            liveReading=null;
            if (!closed) { UpdateLiveButton(); ResumeLive(); }
        }
    }
}
