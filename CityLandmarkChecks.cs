using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    static void CheckCityTypes(Action<string,bool> assert)
    {
        assert("twelve distinct venue slots",CityBuilding.All.Length==12 &&
            CityBuilding.All.Select(b=>b.Code).Distinct().Count()==12 &&
            CityBuilding.All.Select(b=>b.Slot).SequenceEqual(Enumerable.Range(0,12)));
        var examples = new Dictionary<string,string>
        {
            ["friend.SFC"]="game", ["world.sav"]="game", ["asset.uasset"]="game",
            ["kart.nes"]="game", ["map.vpk"]="game", ["cut.Mp4"]="video", ["choir.flac"]="audio",
            ["night.HEIC"]="image", ["book.PDF"]="document", ["notes.one"]="document", ["demo.cs"]="code",
            ["copy.7z"]="archive", ["installer.EXE"]="app", ["model.gguf"]="data", ["notes.dat"]="data",
            ["image.crdownload"]="cache", ["manifest"]="file", ["other.bin"]="file", ["misc.pak"]="file"
        };
        assert("case insensitive examples including unknown packages",
            examples.All(pair=>CityBuilding.ForFile(pair.Key,false).Code==pair.Value));
        var library=new DiskItem(@"D:\SteamApps\common",null,true);
        var assets=library.AddFolder("studio").AddFolder("packs");
        foreach (string name in new[] {"a.PAK","data.DAT0","pack.bin","music.mp4","backup.zip"}) assets.AddFile(name,2);
        assets.Finish();
        assert("nested game packages keep video and archive types",assets.Building.Code=="game" &&
            assets.LeadingBytes==6 && assets.Children.Single(i=>i.Name=="music.mp4").Building.Code=="video" &&
            assets.Children.Single(i=>i.Name=="backup.zip").Building.Code=="archive");
        var root=new DiskItem(@"D:\",null,true);
        var play=root.AddFolder("Games").AddFolder("data");
        play.AddFile("data.dat",7); play.Finish();
        assert("game context follows nested folders",play.Building.Code=="game" &&
            !root.AddFolder("GamesNotes").InGameArea);
        var mixed=root.AddFolder("Media");
        var a=mixed.AddFolder("one"); a.AddFile("clip.mp4",90); a.AddFile("song.mp3",80); a.Finish();
        var b=mixed.AddFolder("two"); b.AddFile("pic.png",90); b.AddFile("record.wav",70); b.Finish();
        mixed.Finish(); mixed.Finish();
        assert("full mixtures propagate when neither subfolder winner is the parent winner",
            a.Building.Code=="video" && b.Building.Code=="image" && mixed.Building.Code=="audio" &&
            mixed.Bytes==330 && mixed.LeadingBytes==150 && mixed.Files==4);
        assert("the shops are actual runner-up types, no filler for an empty group",
            mixed.CompanionTypes().Select(k=>k.Code).SequenceEqual(new[]{"video","image"}) &&
            play.CompanionTypes().Length==0);
        var equal=root.AddFolder("Tie"); equal.AddFile("a.zip",100); equal.AddFile("b.mp3",100); equal.Finish();
        var empty=root.AddFolder("Empty"); empty.Finish();
        var zero=root.AddFolder("Zero"); zero.AddFile("c.pdf",0); zero.Finish();
        assert("nonempty tie and zero folders have predictable identities",
            equal.Building==CityBuilding.Mixed && equal.LeadingBytes==100 &&
            empty.Building==CityBuilding.Other && zero.Building==CityBuilding.Other &&
            zero.Children[0].Building.Code=="document");
        var large=new DiskItem(@"D:\Many",null,true);
        large.AddFile("single.mp4",ByteCityPlan.LotLimit+1);
        for (int i=0;i<ByteCityPlan.LotLimit+2;i++) large.AddFile(i+".wav",1);
        large.Finish();
        var plan=new ByteCityPlan(new DiskSnapshot(large,0));
        assert("folder type counts beyond the street limit", plan.Ranking.Length==ByteCityPlan.LotLimit &&
            large.Files==ByteCityPlan.LotLimit+3 && large.Building.Code=="audio" &&
            large.LeadingBytes==ByteCityPlan.LotLimit+2 && large.Bytes==2*ByteCityPlan.LotLimit+3);
        assert("each block has a landmark per family and side shops for repeats",
            plan.Districts.All(d=>d.Lots.GroupBy(l=>l.Kind).All(g=>g.Count(l=>l.Annex<0)==1 &&
                g.MinBy(l=>l.Rank)!.Annex<0 && g.All(l=>l.Annex is >= -1 and <= 2))));
    }

    void CheckDistrictViews(string directory,Action<string,bool> assert)
    {
        var selected=current;
        assert("demo folder families by total bytes",area.Directories.Select(d=>d.Building.Code)
            .SequenceEqual(new[]{"game","video","code","document","archive","cache"}));
        foreach (var scene in new[] {CityScene.River,CityScene.Harbor,CityScene.Night})
        {
            landscape.SelectedIndex=(int)scene;
            UpdateLayout();
            var glyphs=city.Children.OfType<DiskMap.Glyph>().ToArray();
            var arcs=radar.Children.OfType<DiskMap.Glyph>().ToArray();
            assert(scene+" preserves the selected folder and 24 individual targets",
                current==selected && folderVenue.Text.Contains(current.Building.Venue) && city.Scenery==scene &&
                glyphs.Length==24 && glyphs.Select(g=>g.Item).ToHashSet().SetEquals(arcs.Select(g=>g.Item)) &&
                glyphs.All(g=>city.InputHitTest(g.Probe)==g) && arcs.All(g=>radar.InputHitTest(g.Probe)==g) &&
                glyphs.Single(g=>g.Selected).Item==selected);
            var sizes=glyphs.GroupBy(g=>g.Item.Parent==area).Select(grp=>
                grp.OrderByDescending(g=>g.Item.Bytes).Select(g=>g.TowerHeight).ToArray()).ToArray();
            assert(scene+" venues scale within each folder level",sizes.Length==2 &&
                sizes.All(s=>s[0]>s[^1] && s.SequenceEqual(s.OrderDescending())));
            // The amusement park moves to the hillside by the harbor station.
            var sign=scene==CityScene.Harbor ? new Point(537,137) : new Point(141,177);
            assert(scene+" street sign selects the park, background houses are scenery",
                city.InputHitTest(sign)==glyphs.Single(g=>g.Item==selected) &&
                city.InputHitTest(new Point(33,14)) is not DiskMap.Glyph &&
                mapSigns.IsVisible && city.Signs==DistrictSigns.Names);
            string key=scene.ToString().ToLowerInvariant();
            ConsoleWindow.Capture(this,Path.Combine(directory,key+".png"));
            ConsoleWindow.Capture(city,Path.Combine(directory,key+"-map.png"));
            void ChangeSigns()
            {
                mapSigns.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UpdateLayout();
            }
            ChangeSigns();
            assert(scene+" size line is clickable and the scope only describes the parent",
                city.Signs==DistrictSigns.Totals && scope.Text.Contains("400 GB") &&
                !scope.Text.Contains(selected.Building.Venue) && selectedSize.Text=="144 GB" &&
                city.InputHitTest(sign+new Vector(0,20)) is DiskMap.Glyph sizeLabel && sizeLabel.Item==selected);
            ConsoleWindow.Capture(city,Path.Combine(directory,key+"-sizes.png"));
            ChangeSigns();
            assert(scene+" hidden signs have no hit area, venue targets are unchanged",
                city.Signs==DistrictSigns.Scenic && city.InputHitTest(sign) is not DiskMap.Glyph &&
                city.Children.OfType<DiskMap.Glyph>().All(g=>city.InputHitTest(g.Probe)==g) &&
                current==selected && selectedSize.Text=="144 GB");
            ConsoleWindow.Capture(city,Path.Combine(directory,key+"-scenic.png"));
            ChangeSigns();
            assert(scene+" sign cycle restores names and original selection",city.Signs==DistrictSigns.Names &&
                current==selected && city.InputHitTest(sign) is DiskMap.Glyph nameLabel && nameLabel.Item==selected);
        }
        showGuide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
        assert("folder key keeps map and stops hidden radar",guide.IsVisible && !radar.Moving &&
            !traditionalRadar.IsVisible && guideCells.Count==12 && guideCells[selected.Building].BorderBrush==goldStreet);
        ConsoleWindow.Capture(this,Path.Combine(directory,"night-guide.png"));
        var film=area.Directories[1];
        InspectFolder(film);
        assert("folder hover updates the key without navigation",current==selected &&
            guideCells[film.Building].BorderBrush==goldStreet && folderVenue.Text.Contains(film.Building.Venue));
        var kart=selected.Directories[1];
        InspectFolder(kart);
        assert("small shop hover names the right venue and preserves the parent", current==selected &&
            folderVenue.Text.Contains(UiLang.T("カート場","Kart track")) && scope.Text.Contains(kart.FullPath) &&
            guideCells[selected.Building].BorderBrush==goldStreet);
        InspectFolder(null);
        showGuide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
        assert("map and radar restored together",!guide.IsVisible && traditionalRadar.IsVisible && current==selected &&
            radar.Moving==city.Moving);
    }

    // Exercise the production enumerator on test-owned files that cannot be opened
    // by a second reader. No demo classification is supplied here.
    static void CheckScannedVenues(string directory,Action<string,bool> assert)
    {
        string root=Directory.CreateDirectory(Path.Combine(directory,"venues-"+Guid.NewGuid().ToString("N"))).FullName;
        var testFiles=new Dictionary<string,string>
        {
            ["Games/sample.dat0"]="game", ["Movies/video.MP4"]="video", ["Sound/mix.flac"]="audio",
            ["Gallery/snap.heic"]="image", ["Books/note.pdf"]="document", ["Dev/main.cs"]="code",
            ["Packages/send.7z"]="archive", ["Apps/install.apk"]="app", ["Storage/notes.sqlite"]="data",
            ["Cache/download.part"]="cache", ["Unknown/readme"]="file"
        };
        foreach (var name in testFiles.Keys)
        {
            string path=Path.Combine(root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path,new byte[17]);
        }
        using var locked=new FileStream(Path.Combine(root,"Games/sample.dat0"),FileMode.Open,FileAccess.Read,FileShare.None);
        var first=DiskSnapshot.Read(root,CancellationToken.None);
        var initial=new ByteCityPlan(first);
        assert("real enumeration classifies files without reading their contents",
            first.Root.Bytes==17*testFiles.Count && first.Skipped==0 && !first.Demo &&
            initial.Ranking.Length==testFiles.Count && initial.Ranking.All(l=>
                l.Kind==testFiles[Path.GetRelativePath(root,l.Item.FullPath).Replace('\\','/')] &&
                l.Item.Parent?.Building==l.Item.Building));
        File.WriteAllBytes(Path.Combine(root,"Games/clip.mp4"),new byte[39]);
        var second=DiskSnapshot.Read(root,CancellationToken.None);
        var updated=new ByteCityPlan(second,initial);
        var games=second.Root.Directories.Single(d=>d.Name=="Games");
        assert("rescan changes the winning venue and preserves surviving addresses",
            games.Building.Code=="video" && games.Bytes==56 && games.LeadingBytes==39 &&
            first.Root.Directories.Single(d=>d.Name=="Games").Building.Code=="game" &&
            initial.Ranking.All(old=>updated.Ranking.Single(now=>now.Item.FullPath==old.Item.FullPath).Address==old.Address));
    }
}
