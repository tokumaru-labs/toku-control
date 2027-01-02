using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    static void CheckIncrementalScan(string directory,Action<string,bool> assert)
    {
        var root=Directory.CreateDirectory(Path.Combine(directory,"delta-"+Guid.NewGuid().ToString("N"))).FullName;
        var cold=Directory.CreateDirectory(Path.Combine(root,"Cold")).FullName;
        var hot=Directory.CreateDirectory(Path.Combine(root,"Hot")).FullName;
        long bytes=2;
        DateTime written=default;
        int visits=0;
        IEnumerable<DiskSnapshot.Entry> Entries(string path)
        {
            if (path==root)
            {
                yield return new("Cold",FileAttributes.Directory);
                yield return new("Hot",FileAttributes.Directory,WrittenUtc:written);
                yield return new("link",FileAttributes.Directory|FileAttributes.ReparsePoint);
            }
            else if (path==cold)
            {
                visits++;
                yield return new("large.jpg",FileAttributes.Normal,100);
                yield return new("offline",FileAttributes.Offline);
                yield return new("unreadable",FileAttributes.Directory);
            }
            else if (path==hot) yield return new("file.mp3",FileAttributes.Normal,bytes);
            else throw new InvalidOperationException("walked outside the fixture");
        }
        var before=DiskSnapshot.Scan(root,default,null,Entries);
        var shared=before.Root.Directories[0];
        var touches=new DiskChanges();
        touches.Add(@"hot\file.mp3",false);
        touches.Add(@"link\ignored.txt",true);
        bytes=110;
        var delta=new DiskDelta(before.Root,touches);
        var after=DiskSnapshot.Scan(root,default,null,Entries,delta);
        var city=new ByteCityPlan(after,null,default,delta);
        assert("live staging preserves the old parent rank and metadata",visits==1 &&
            shared.Rank==1 && shared.Parent==before.Root && before.Root.Bytes==102 &&
            after.Root.Bytes==210 && after.Root.Building.Code=="audio" && after.Root.Directories[1]==shared &&
            after.Skipped==3 && after.Unreadable==1 && city.First[after.Root].Item.Bytes==110);
        delta.Commit();
        assert("live commit fixes shared ranks without reading a cold subtree",visits==1 && shared.Rank==2 &&
            shared.Parent==after.Root && city.Ranking.All(l=>DiskTarget.RootOf(l.Item)==after.Root));
        var duplicate=new DiskDelta(after.Root,touches);
        _=DiskSnapshot.Scan(root,default,null,Entries,duplicate);
        assert("live identical notifications preserve the current plan",duplicate.Unchanged && visits==1 &&
            shared.Parent==after.Root && shared.Rank==2);
        var late=new DiskChanges();
        late.Add("Hot",false);
        written=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        var stamp=new DiskDelta(after.Root,late);
        _=DiskSnapshot.Scan(root,default,null,Entries,stamp);
        var held=after.Root.Directories[0];
        assert("live late folder timestamp leaves visible snapshot untouched until commit",
            stamp.Unchanged && held.WrittenUtc==default);
        stamp.Commit();
        assert("live late folder timestamp refreshes the file action guard without redraw",
            held.WrittenUtc==written && after.Root.Directories[0]==held && visits==1);
        var replacement=new DiskChanges();
        replacement.Add(@"Hot\file.mp3",true);
        var replaced=new DiskDelta(after.Root,replacement);
        _=DiskSnapshot.Scan(root,default,null,Entries,replaced);
        assert("live explicit replacements invalidate even identical metadata",!replaced.Unchanged &&
            replaced.Replaced(after.Root.Directories[0].Children.Single()));
        var flood=new DiskChanges();
        for (int i=0;i<5000;i++) flood.Add($"file-{i}",true);
        var recovered=DiskSnapshot.Scan(root,default,null,Entries,new DiskDelta(after.Root,flood));
        assert("live bounded notification batch falls back to a complete safe scan",
            flood.Full && flood.Names.Count==0 && visits==2 && recovered.Skipped==3 && recovered.Root.Bytes==210);
    }

    async Task CheckLiveOrdering(TestBin bin,string directory,Action<string,bool> assert)
    {
        await CheckLiveReplacement(directory,assert);
        var root=Directory.CreateDirectory(Path.Combine(directory,"order-"+Guid.NewGuid().ToString("N"))).FullName;
        var file=Path.Combine(root,"original.txt");
        File.WriteAllBytes(file,[1]);
        // Gate the worker after the enumeration, before publishing it. Do not
        // block the dispatcher or invoke a real volume operation in these cases.
        async Task DuringScan(Func<Task> start,Action late)
        {
            int calls=0;
            var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bin.OnVolumeCheck=()=>
            {
                if (Interlocked.Increment(ref calls)!=2 || Dispatcher.CheckAccess()) return;
                entered.TrySetResult();
                if (!resume.Task.Wait(10000)) throw new IOException("Test worker timed out");
            };
            Task work=start();
            try { await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); late(); }
            finally { bin.OnVolumeCheck=null; resume.TrySetResult(); }
            await work;
        }
        async Task Settled(Func<bool> ready)
        {
            for (int i=0;i<250;i++)
            {
                if (ready()) return;
                await Task.Delay(40);
            }
            throw new TimeoutException("Live notification not reconciled");
        }
        await DuringScan(()=>Load(root),()=>File.AppendAllText(file,"a"));
        await Settled(()=>snapshot?.Root.Bytes==2);
        assert("live armed before the initial scan finishes",snapshot?.Root.Files==1 && liveWatch!=null);
        UpdateLayout();
        assert("live compact layout keeps the button and both totals",liveToggle.IsVisible &&
            liveToggle.ActualWidth>=70 && !liveNote.IsVisible && logical.ActualWidth>150 && driveUse.ActualWidth>150);
        await DuringScan(()=> { File.AppendAllText(file,"b");return Task.CompletedTask; },()=>
        {
            ChooseItem(current.Children.Single(),Order.Contents,ModifierKeys.None);
            File.AppendAllText(file,"c");
        });
        await Settled(()=>snapshot?.Root.Bytes==4);
        assert("live queues changes made during an update and keeps the latest selection",
            selection.Lead?.FullPath==file && selection.Bytes==4 && CanAct(selection.Lead));
        await DuringScan(()=> { File.AppendAllText(file,"d");return Task.CompletedTask; },()=>GrowthPress(liveToggle));
        await Settled(()=>liveReading==null);
        assert("live OFF discards an in-flight read",snapshot?.Root.Bytes==4 && liveWatch==null && !liveTimer.IsEnabled);
        GrowthPress(liveToggle); await PendingScan;
        var saved=bin.Contents;
        bin.Contents=saved with { VolumeId="substitute" };
        File.AppendAllText(file,"e");
        await Settled(()=>liveWatch==null);
        assert("live rejects a changed volume and exposes recovery",Equals(liveToggle.Content,"LIVE !") &&
            snapshot?.Root.Bytes==5 && !liveTimer.IsEnabled && refresh.IsEnabled);
        bin.Contents=saved;
        GrowthPress(liveToggle); await PendingScan;
        assert("live retry reconciles a verified root",snapshot?.Root.Bytes==6 && liveWatch!=null &&
            Equals(liveToggle.Content,"LIVE ON"));
        await DuringScan(()=> { File.AppendAllText(file,"f");return Task.CompletedTask; },Close);
        await Settled(()=>liveReading==null);
        assert("live closing cancels a worker and releases the monitor",closed && liveWatch==null &&
            !liveTimer.IsEnabled && snapshot?.Root.Bytes==6);
    }

    async Task CheckLiveReplacement(string directory,Action<string,bool> assert)
    {
        string here=Directory.CreateDirectory(Path.Combine(directory,"replace-"+Guid.NewGuid().ToString("N"))).FullName;
        string root=Directory.CreateDirectory(Path.Combine(here,"Town")).FullName;
        string path=Path.Combine(root,"target.txt");
        File.WriteAllBytes(path,[1,2,3]);
        File.WriteAllBytes(Path.Combine(root,"keep.txt"),[4]);
        await Load(root);
        UseStreet(true);
        DiskItem Target()=>snapshot!.Root.Children.Single(f=>f.Name=="target.txt");
        void Mark()
        {
            ChooseItem(current.Children.Single(f=>f.Name=="keep.txt"),Order.Contents,ModifierKeys.None);
            ChooseItem(Target(),Order.Contents,ModifierKeys.Control);
            if (selection.Count!=2 || selection.Lead!=Target() || chosen?.Item!=Target() || !trashSelected.IsEnabled)
                throw new InvalidOperationException("Could not set up replacement selection");
        }
        void Replace(int bytes)
        {
            var old=Target();
            File.Move(path,Path.Combine(here,Guid.NewGuid().ToString("N")));
            File.WriteAllBytes(path,new byte[bytes]);
            File.SetCreationTimeUtc(path,old.CreatedUtc);
            File.SetLastWriteTimeUtc(path,old.WrittenUtc);
        }
        bool Released()=>selection.Count==0 && selection.Lead==null && selection.Anchor==null && chosen==null &&
            listing.SelectedItems.Count==0 && !copySelected.IsEnabled && !cutSelected.IsEnabled && !trashSelected.IsEnabled;
        Mark();
        var first=Target();
        GrowthPress(liveToggle);
        Replace(9);
        GrowthPress(liveToggle);
        await PendingScan;
        assert("live resume never selects a different file with matching timestamps",
            Target().Bytes==9 && Target().CreatedUtc==first.CreatedUtc && Released() && current.FullPath==root);
        async Task Swap(bool overflow)
        {
            Mark();
            var old=Target();
            Replace(9);
            if (overflow) liveWatch!.Recover();
            for (int i=0;i<200 && Target()==old;i++) await Task.Delay(40);
            if (Target()==old || Target().CreatedUtc!=old.CreatedUtc || Target().WrittenUtc!=old.WrittenUtc ||
                Target().Bytes!=old.Bytes) throw new InvalidOperationException("Replacement did not preserve metadata");
        }
        await Swap(true);
        assert("live overflow discards action targets even for a metadata identical replacement",Released());
        await Swap(false);
        assert("live observed replacement keeps only the unchanged member",selection.Count==1 &&
            selection.Lead?.Name=="keep.txt" && chosen==null && !selection.Contains(Target()) &&
            selection.Items.SetEquals(listing.SelectedItems.Cast<DiskItem>()));
        UseStreet(false);
    }

    // Only write fixtures under the explicitly requested verification directory.
    // The live cases wait on published data, never call Load to force a change.
    async Task CheckCityLive(string directory,Action<string,bool> assert)
    {
        var here=Directory.CreateDirectory(Path.Combine(directory,"live-"+Guid.NewGuid().ToString("N"))).FullName;
        var root=Directory.CreateDirectory(Path.Combine(here,"Town")).FullName;
        string At(string name) => Path.Combine(root,name);
        var times=new Dictionary<string,long>();
        async Task Until(string label,Func<bool> ready)
        {
            long start=Environment.TickCount64;
            while (!ready())
            {
                if (Environment.TickCount64-start>12000)
                    throw new TimeoutException($"{label} / {liveToggle.Content} / {snapshot?.Root.Files} / {snapshot?.Root.Bytes}");
                await Task.Delay(40);
            }
            times[label]=Environment.TickCount64-start;
            UpdateLayout();
        }
        void Capture(string name)
        {
            UpdateLayout();
            ConsoleWindow.Capture(city,Path.Combine(directory,"live-"+name+".png"));
        }
        void Add(string name,int n=1) => File.WriteAllBytes(At(name),new byte[n]);
        void Delete(string name) => File.Delete(At(name));
        DiskItem Root()=>snapshot!.Root;
        void Verify(string label)
        {
            var check=DiskSnapshot.Read(root,CancellationToken.None);
            static IEnumerable<string> Outline(DiskItem item)
            {
                yield return $"{item.FullPath}|{item.Folder}|{item.Bytes}|{item.Files}|{item.Rank}|{item.Building.Code}|{item.LeadingBytes}";
                if (item.Folder)
                    foreach (var child in item.Children)
                        foreach (var key in Outline(child)) yield return key;
            }
            assert(label,Outline(check.Root).SequenceEqual(Outline(Root())) &&
                plan!.Ranking.All(l=>DiskTarget.RootOf(l.Item)==Root()) &&
                plan.First.All(p=>DiskTarget.RootOf(p.Key)==Root()) &&
                snapshot!.Skipped==check.Skipped && snapshot.Unreadable==check.Unreadable);
        }

        Width=1140; Height=666;
        UseStreet(true);
        ShowSample(); UpdateLayout();
        assert("live sample has no watch or LIVE action",liveWatch==null && !liveToggle.IsVisible);
        if (!motion) GrowthPress(effects);
        await Load(root); UpdateLayout();
        assert("live enabled on a real empty directory",liveWatch!=null && liveToggle.IsVisible &&
            liveToggle.IsEnabled && Equals(liveToggle.Content,"LIVE ON") && streetMode && !CityVisible &&
            city.Displayed.Count==0 && !switchView.IsEnabled);
        Add("one.txt");
        await Until("first file",()=>Root().Files==1);
        assert("live first house remains on the visible map",!CityVisible && switchView.IsEnabled &&
            city.Development.Homes==1 && Root().Bytes==1 && current==Root() && liveWatch!=null);
        await Until("first home visible",()=>!city.Replaying && city.Displayed.Homes==1);
        assert("live construction finishes while FX is on",motion && city.Moving && city.Displayed.Count==1);
        if (motion) GrowthPress(effects);
        Capture("first");
        var first=GrowthPixels(city);
        int revision=selection.Revision;
        for (int n=1;n<96;n++) Add($"home-{n:000}.txt",0);
        await Until("95 files added",()=>Root().Files==96);
        var village=GrowthPixels(city);
        Capture("village");
        assert("live net change on a wide layout",liveNote.IsVisible && liveNote.Text.Contains("+95") &&
            liveNote.ActualWidth>=110 && logical.ActualWidth>150);
        assert("live copy burst coalesced and real homes drawn",selection.Revision-revision==2 &&
            city.Displayed.Homes==75 && Root().Bytes==1 && Changed(first,village)>17000 &&
            listing.Items.Count==96 && plan!.Ranking.Length==96 && !CityVisible);
        var view=ConsoleWindow.Descendants<ScrollViewer>(listing).First();
        view.ScrollToVerticalOffset(21); UpdateLayout();
        var scroll=view.VerticalOffset;
        using(var stream=File.OpenWrite(At("one.txt"))) stream.SetLength(10_000_000);
        await Until("resize",()=>Root().Bytes==10_000_000);
        Capture("larger");
        assert("live resizing alone raises skyline and retains scroll",Root().Files==96 && liveNote.Text.Contains("+10 MB") &&
            city.Displayed==new CityGrowth(75,8,20) && Changed(village,GrowthPixels(city))>4000 &&
            scroll>0 && Math.Abs(scroll-view.VerticalOffset)<1);
        ConsoleWindow.Capture(this,Path.Combine(directory,"live-window.png"));
        for (int n=1;n<96;n++) Delete($"home-{n:000}.txt");
        using(var stream=File.OpenWrite(At("one.txt"))) stream.SetLength(1);
        await Until("95 files removed",()=>Root().Files==1 && Root().Bytes==1);
        Capture("restored");
        assert("live reductions report both file and size deltas",liveNote.Text.Contains("-95") &&
            liveNote.Text.Contains("-10 MB") && liveNote.Foreground==Retro.Amber);
        assert("live removal restores identical ground without motion",
            GrowthPixels(city).SequenceEqual(first) && !city.Replaying && listing.Items.Count==1);
        Delete("one.txt");
        await Until("last file removed",()=>Root().Files==0);
        assert("live last file disappears",city.Displayed==default && !replayGrowth.IsEnabled && !switchView.IsEnabled);

        GrowthPress(liveToggle);
        var frozen=snapshot;
        Directory.CreateDirectory(At(@"A\same")); Directory.CreateDirectory(At(@"B\same"));
        Add(@"A\same\a.txt",9); Add(@"A\same\b.txt",4); Add(@"B\same\a.txt",14);
        await Task.Delay(650);
        assert("live OFF releases the watch and freezes totals",liveWatch==null && !liveTimer.IsEnabled &&
            Equals(liveToggle.Content,"LIVE OFF") && snapshot==frozen && Root().Files==0);
        GrowthPress(liveToggle);
        await PendingScan;
        assert("live ON catches up with paused changes",liveWatch!=null && Root().Files==3 && Root().Bytes==27 &&
            !CityVisible && city.Development.Homes==3);
        var stable=Root().Directories.Single(d=>d.Name=="A");
        SelectFolder(stable);
        SelectFolder(stable.Directories.Single());
        ChooseItem(current.Children[0],Order.Contents,ModifierKeys.None);
        ChooseItem(current.Children[1],Order.Contents,ModifierKeys.Control);
        var saved=current;
        Add(@"B\same\trailer.mp4",30);
        await Until("nested add",()=>Root().Files==4);
        assert("live untouched district shared",current==saved && area==stable && stable.Parent==Root());
        assert("live nested edit updates the correct map scope",area.Bytes==13 && current.Rank==1 &&
            city.Development.Homes==2 && Root().Bytes==57 && Root().Building.Code=="video" &&
            plan!.First[Root()].Item.Name=="trailer.mp4");
        assert("live cross-district edit preserves selection",selection.Count==2 && selection.Bytes==13 &&
            selection.Lead?.Name=="b.txt");
        Verify("live incremental cross-branch snapshot matches independent enumeration");
        Add(@"A\same\song.mp3",52);
        await Until("new local leader",()=>Root().Bytes==109);
        assert("live rebinding follows paths across reordered ranks and keeps shift anchor",
            current.FullPath==At(@"A\same") && area.Rank==1 && area.Name=="A" && city.Development.Homes==3 &&
            selection.Count==2 && selection.Bytes==13 && selection.Anchor?.Name=="b.txt" &&
            selection.Lead==selection.Anchor && selection.Items.SetEquals(listing.SelectedItems.Cast<DiskItem>()) &&
            selection.Items.All(f=>f.Parent==current) && plan!.First[area].Kind=="audio" &&
            plan.First[Root()].Item.Name=="song.mp3" && current.Building.Code=="audio");
        Delete(@"A\same\a.txt");
        await Until("selected file removed",()=>Root().Bytes==100);
        assert("live selection never follows a new row or duplicate leaf",selection.Count==1 &&
            selection.Lead?.FullPath==At(@"A\same\b.txt") && listing.SelectedItem==selection.Lead);
        GoBack();
        assert("live history rebinds",current.FullPath==At("A") && area==Root() && city.Development.Homes==4);
        UseStreet(true);
        var track=plan!.Ranking.Single(f=>f.Item.Name=="song.mp3");
        SelectLot(track.Item);
        street.ZoomTo(2);
        File.Move(At(@"B\same\trailer.mp4"),At(@"A\same\game.srm"));
        await Until("move and change type",()=>plan!.Ranking.Any(l=>l.Item.Name=="game.srm"));
        assert("live street view preserves zoom lot selection and rebuilds venues",CityVisible && street.Zoom==200 &&
            chosen?.Address==track.Address && chosen.Item.FullPath==track.Item.FullPath && selection.Lead==chosen.Item &&
            plan!.Ranking.Single(l=>l.Item.Name=="game.srm").Kind=="game" && !plan.Ranking.Any(l=>l.Kind=="video") &&
            current.Bytes==86 && listing.Items.Count==3 && plateButtons.ContainsKey(chosen));
        Verify("live move and type change match full scan");
        File.Move(At(@"A\same\song.mp3"),At(@"A\same\film.mp4"));
        await Until("selected rename",()=>plan!.Ranking.Any(l=>l.Item.Name=="film.mp4"));
        assert("live renamed selection is released without retargeting",selection.Count==0 &&
            chosen==null && current.Building.Code=="video" && activeMeta.Text=="");
        UseStreet(false);
        Directory.Move(At(@"A\same"),At(@"A\moved"));
        await Until("folder rename",()=>current.FullPath==At("A"));
        assert("live missing current folder returns to closest surviving parent",current.Directories.Single().Name=="moved" &&
            area==Root() && listing.Items.Count==1 && selection.Count==0);
        Verify("live moved directory matches full scan");

        var old=Root();
        SetBatchBusy(true);
        try
        {
            Add("pending.txt",7);
            await Until("busy notification",()=>liveWatch!.Pending);
            await Task.Delay(450);
            assert("live held during a file operation",Root()==old && liveReading==null && !main.IsEnabled);
        }
        finally { SetBatchBusy(false); }
        await Until("batch released",()=>Root().Bytes==107);
        var monitor=liveWatch!;
        old=Root();
        monitor.Recover();
        await Until("overflow recovery",()=>Root()!=old);
        assert("live lost notifications request full reconciliation",Root().Bytes==107 && Root().Files==5 &&
            Root().Directories.All(d=>!old.Directories.Contains(d)) && liveWatch==monitor);
        Verify("live recovery matches full scan");
        var next=Directory.CreateDirectory(Path.Combine(here,"Next")).FullName;
        Add("stale.txt");
        await Load(next);
        File.WriteAllText(Path.Combine(next,"fresh.txt"),"abc");
        Add("ignore.txt");
        await Until("root switched",()=>Root().Files==1);
        assert("live only listens to the new root",Root().Name==next && Root().Bytes==3 &&
            Root().Children.Single().Name=="fresh.txt" && liveWatch!=monitor);
        var unchanged=Root();
        await Task.Delay(800);
        assert("live idle has no periodic scan or timer",Root()==unchanged && !liveTimer.IsEnabled && liveReading==null);
        await CheckLivingTown(here,directory,assert,Until);
        await Load(next);
        File.WriteAllText(Path.Combine(next,"pending.txt"),"ignored");
        await Until("pending before demo",()=>liveWatch!.Pending);
        ShowSample();
        await Task.Delay(650);
        assert("live switch to sample drops queued notifications",snapshot!.Demo && liveWatch==null &&
            !liveTimer.IsEnabled && liveReading==null && !liveToggle.IsVisible && Root().Bytes==400_000_000_000);
        File.WriteAllText(Path.Combine(directory,"live-times.json"),JsonSerializer.Serialize(times));
    }

    async Task CheckLivingTown(string here,string directory,Action<string,bool> assert,
        Func<string,Func<bool>,Task> until)
    {
        string root=Directory.CreateDirectory(Path.Combine(here,"Riverside")).FullName;
        string[] areas=["Games","Cinema","Music","Photos","Books","Studio"];
        string[] extensions=["srm","mp4","mp3","jpg","txt","cs"];
        string Address(int block,int file)=>Path.Combine(root,areas[block],$"sample-{file:00}."+extensions[block]);
        for (int b=0;b<areas.Length;b++)
        {
            Directory.CreateDirectory(Path.Combine(root,areas[b]));
            File.WriteAllBytes(Address(b,0),new byte[6-b]);
        }
        await Load(root);
        SelectFolder(current.Directories[0]);
        UpdateLayout();
        ConsoleWindow.Capture(city,Path.Combine(directory,"live-river-start.png"));
        var before=GrowthPixels(city);
        if (!motion) GrowthPress(effects);
        for (int b=0;b<areas.Length;b++)
            for (int i=1;i<=15;i++)
            {
                using var f=File.Create(Address(b,i));
                f.SetLength(20_000*(6-b));
            }
        await until("six districts",()=>area.Files==96 && area.Bytes==6_300_021);
        await until("live build complete",()=>city.Displayed.Homes==75 && !city.Replaying);
        assert("live file and byte changes survive late metadata notifications",
            liveNote.Text.Contains("+90") && liveNote.Text.Contains("+6.3 MB"));
        assert("live six district map keeps focus and renders new homes",city.Moving && !CityVisible &&
            current.Name=="Games" && current.Files==16 && current.Bytes==1_800_006 &&
            Changed(before,GrowthPixels(city))>15_000 && city.Displayed.Commerce==6 &&
            city.Children.OfType<DiskMap.Glyph>().Select(g=>g.Item.Building.Code)
              .ToHashSet().SetEquals(new[]{"game","video","audio","image","document","code"}));
        ConsoleWindow.Capture(city,Path.Combine(directory,"live-river-grown.png"));
        ConsoleWindow.Capture(this,Path.Combine(directory,"live-river-window.png"));
        for (int b=0;b<areas.Length;b++)
            for (int i=1;i<=15;i++) File.Delete(Address(b,i));
        await until("six districts reduced",()=>area.Files==6 && area.Bytes==21);
        assert("live six districts shrink with no replay",current.Name=="Games" && city.Displayed.Count==6 &&
            !city.Replaying && area.Directories.All(d=>d.Files==1));
    }
}
