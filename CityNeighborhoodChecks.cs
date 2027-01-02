using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    void CheckNeighborhoods(string folder,Action<string,bool> assert)
    {
        var games=current;
        var park=city.Children.OfType<DiskMap.Glyph>().Single(g=>g.Item==games);
        assert("two actual companion shops select the parent, never another file",
            games.CompanionTypes().Length==2 &&
            city.InputHitTest(new Point(99,155))==park && city.InputHitTest(new Point(183,155))==park &&
            city.InputHitTest(new Point(58,131)) is DiskMap.Glyph tent && tent.Item.Name=="RPG");
        foreach(var scene in new[]{CityScene.River,CityScene.Harbor,CityScene.Night})
        {
            landscape.SelectedIndex=(int)scene;
            UpdateLayout();
            string key=scene.ToString().ToLowerInvariant();
            ConsoleWindow.Capture(city,Path.Combine(folder,"town-"+key+".png"));
            var spots=city.Children.OfType<DiskMap.Glyph>().ToArray();
            assert(scene+" occupied blocks have irregular streets and reachable entrances",
                spots.Count(g=>g.Item.Parent==area)==6 &&
                spots.Where(g=>g.Item.Parent==area).Select(g=>g.Probe.X).Distinct().Count()==6 &&
                spots.Where(g=>g.Item.Parent==area).Select(g=>Math.Round(g.Probe.Y)).Distinct().Count()>=5 &&
                spots.All(g=>city.InputHitTest(g.Probe)==g));
        }
        landscape.SelectedIndex=(int)CityScene.River; UpdateLayout();
        // Six equal districts maximise all landmark and sign dimensions together.
        // Test actual WPF hit results at independent landmarks, NOT just model data.
        var root=new DiskItem(@"D:\",null,true);
        string[] suffix={"sav","mp4","cs","pdf","zip","tmp"};
        for(int i=0;i<6;i++)
        {
            var zone=root.AddFolder($"{i+1:00} Long district name・長いフォルダー名の表示確認");
            for(int j=0;j<6;j++)
            {
                var part=zone.AddFolder($"Side street {j+1}");
                part.AddFile("main."+suffix[i],1100-j*90);
                part.AddFile("cover.heic",45);
                part.AddFile("song.flac",36);
                part.Finish();
            }
            zone.Finish();
        }
        root.Finish();
        // WPF InputHitTest ignores detached visuals. Exercise the live map
        // inside the actual Viewbox, then restore the demo before we yield.
        var map=city;
        void Layout()
        {
            UpdateLayout();
            if(!map.IsVisible || PresentationSource.FromVisual(map)==null)
                throw new InvalidOperationException("District hit testing requires a visible window");
        }
        foreach(var scene in new[]{ CityScene.River,CityScene.Harbor,CityScene.Night })
        {
            map.Scenery=scene;
            foreach(var mode in Enum.GetValues<DistrictSigns>())
            {
                map.Signs=mode;
                map.Draw(root.Directories,root.Directories[0],root); Layout();
                var glyphs=map.Children.OfType<DiskMap.Glyph>().ToArray();
                assert($"{scene} {mode} all 42 targets remain accessible with long names",glyphs.Length==42 &&
                    glyphs.All(g=>map.InputHitTest(g.Probe)==g) && glyphs.Select(g=>g.Item).Distinct().Count()==42);
                if(mode==DistrictSigns.Totals)
                {
                    // Probe across both rows of every sign, including the edges.
                    Point[] starts=scene==CityScene.Harbor ?
                        [new(537,126),new(201,110),new(352,92),new(94,259),new(280,358),new(475,352)] :
                        [new(141,166),new(280,119),new(482,156),new(127,368),new(362,403),new(538,439)];
                    bool clear=true;
                    for(int i=0;i<6;i++)
                        for(int x=-71;x<=71;x+=2)
                            for(int y=1;y<40;y+=3)
                                if(map.InputHitTest(starts[i]+new Vector(x,y)) is not DiskMap.Glyph sign ||
                                    sign.Item!=root.Directories[i]) clear=false;
                    assert(scene+" each full nameplate belongs to its own folder, no shop covers it",clear);
                    ConsoleWindow.Capture(map,Path.Combine(folder,scene.ToString().ToLowerInvariant()+"-busy.png"));
                }
            }
        }
        // Independent maximum data targets for a single oversized child in each block.
        var varied=new DiskItem(@"D:\",null,true);
        foreach(string ext in new[]{"jpg","mp3","apk","sqlite","other","mp4"})
        {
            var zone=varied.AddFolder(ext);
            var part=zone.AddFolder("large");
            part.AddFile("file."+ext,100000);
            part.Finish();
            if(ext=="mp4") zone.AddFile("equal.wav",100000);
            zone.Finish();
        }
        varied.Finish();
        map.Scenery=CityScene.River; map.Signs=DistrictSigns.Names;
        map.Draw(varied.Directories,varied.Directories[0],varied); Layout();
        var types=map.Children.OfType<DiskMap.Glyph>().ToArray();
        assert("additional building families including ties can all be selected",types.Length==12 &&
            types.Any(g=>g.Item.Building==CityBuilding.Mixed) && types.All(g=>map.InputHitTest(g.Probe)==g));
        ConsoleWindow.Capture(map,Path.Combine(folder,"varied-map.png"));
        RefreshDistricts(); UpdateLayout();
    }

    async Task CheckTransport(string folder,Action<string,bool> assert)
    {
        var before=motion;
        void Switch() => effects.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!motion) Switch();
        foreach(var scene in new[]{CityScene.River,CityScene.Harbor})
        {
            landscape.SelectedIndex=(int)scene; UpdateLayout();
            var lane=city.Children.OfType<Canvas>().Single(c=>c.Clip!=null);
            var vehicle=(FrameworkElement)lane.Children[0];
            var transform=(TranslateTransform)vehicle.RenderTransform;
            double start=transform.X;
            await Task.Delay(500);
            assert(scene+" street traffic advances outside hit testing",city.Moving && !lane.IsHitTestVisible &&
                transform.HasAnimatedProperties && Math.Abs(start-transform.X)>1);
            Switch();
            double paused=transform.X;
            await Task.Delay(95);
            assert(scene+" FX stops vehicle motion and sweep",!city.Moving && !radar.Moving &&
                !transform.HasAnimatedProperties && paused==transform.X);
            ConsoleWindow.Capture(city,Path.Combine(folder,scene.ToString().ToLowerInvariant()+"-stopped.png"));
            Switch();
        }
        switchView.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
        assert("hidden district vehicles stop and sign controls stay off the street",
            CityVisible && !mapSigns.IsVisible && !city.Moving);
        switchView.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
        landscape.SelectedIndex=(int)CityScene.River;
        if(!before) Switch();
        UpdateLayout();
    }
}
