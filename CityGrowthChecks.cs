using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TokuControl;

internal sealed partial class DiskDeckWindow
{
    // Sample the actual visible WPF surface, including background pixels.
    static int[] GrowthPixels(DiskMap map)
    {
        map.UpdateLayout();
        var drawing=new DrawingVisual();
        using (var dc=drawing.RenderOpen())
            dc.DrawRectangle(new VisualBrush(map),null,new Rect(0,0,624,496));
        var frame=new RenderTargetBitmap(624,496,96,96,PixelFormats.Pbgra32);
        frame.Render(drawing);
        var pixels=new int[624*496];
        frame.CopyPixels(pixels,624*4,0);
        return pixels;
    }
    static int Changed(int[] a,int[] b) => a.Zip(b,(x,y)=>x!=y).Count(d=>d);
    static void GrowthPress(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    async Task CheckCityGrowth(string folder, Action<string,bool> assert)
    {
        var before=current;
        var originalMotion=motion;
        if (!motion) GrowthPress(effects);
        UpdateLayout();
        var final=city.Development;
        assert("growth uses map totals rather than the focused 16-file group",
            area.Files==96 && current.Files==16 && area.Bytes==400_000_000_000 &&
            final.Homes==75 && final.Commerce==44 && growthMode.IsVisible && replayGrowth.IsEnabled);
        assert("empty scope and small zero-byte files",CityGrowth.For(0,0)==default &&
            CityGrowth.For(1,0).Count==1 && CityGrowth.For(64,0).Count==64);
        assert("growth stays monotone up to drive scale with a fixed upper bound",
            new long[]{64,96,1000,10_000,100_000,1_000_000}.Select(n=>CityGrowth.For(n,0).Homes)
                .SequenceEqual(new[]{64,75,94,109,123,136}) &&
            CityGrowth.For(long.MaxValue,long.MaxValue)==new CityGrowth(136,48,70));
        var spot=city.Children.OfType<DiskMap.Glyph>().Single(g=>g.Item==before);
        GrowthPress(replayGrowth);
        assert("replay starts at grass without disturbing active file controls",
            city.Replaying && city.Displayed.Count==0 && current==before && area.Files==96 && selection.Count==0);
        UpdateLayout();
        ConsoleWindow.Capture(city,Path.Combine(folder,"opening.png"));
        await Task.Delay(620);
        assert("replay progresses while the same folder remains clickable",
            city.Replaying && city.Displayed.Count>0 && city.Displayed.Count<final.Count &&
            city.InputHitTest(spot.Probe)==spot && selectedSize.Text=="144 GB" && amount.Text=="144 GB");
        ConsoleWindow.Capture(this,Path.Combine(folder,"building.png"));
        GrowthPress(replayGrowth);
        assert("show current restores final map",!city.Replaying && city.Displayed==final);
        GrowthPress(replayGrowth); GrowthPress(effects);
        assert("FX off ends transient growth and disables animation",
            !city.Replaying && city.Displayed==final && !replayGrowth.IsEnabled);
        GrowthPress(growthMode); UpdateLayout();
        assert("fixed town retains existing landmarks and selection",!city.GrowingCity && !replayGrowth.IsVisible &&
            city.Children.OfType<DiskMap.Glyph>().Count()==24 && current==before);
        ConsoleWindow.Capture(this,Path.Combine(folder,"classic.png"));
        GrowthPress(growthMode); GrowthPress(effects); GrowthPress(replayGrowth);
        UseStreet(true); UpdateLayout();
        assert("street view cancels replay and hides both controls",!city.Replaying &&
            !growthMode.IsVisible && !replayGrowth.IsVisible && CityVisible && current==before);
        UseStreet(false);
        GrowthPress(replayGrowth);
        landscape.SelectedIndex=(int)CityScene.Towers; UpdateLayout();
        assert("towers have no active growth", !city.Replaying && !growthMode.IsVisible && !replayGrowth.IsVisible);
        landscape.SelectedIndex=(int)CityScene.River;
        GrowthPress(effects);
        // Static fixtures have no landmarks or varying traffic. Differences in
        // the captures must be produced by the new residential layer itself.
        void Draw(int files,long bytes,string name)
        {
            var sample=new DiskItem(@"D:\",null,true);
            for(int i=0;i<files;i++) sample.AddFile(i+".bin",i==0 ? bytes : 0);
            sample.Finish();
            city.Draw([],sample,sample); UpdateLayout();
            ConsoleWindow.Capture(city,Path.Combine(folder,name+".png"));
        }
        foreach (var scene in new[]{CityScene.River,CityScene.Harbor,CityScene.Night})
        {
            city.Scenery=scene;
            string key="growth-"+scene.ToString().ToLowerInvariant();
            Draw(1,100,key+"-first");
            var first=GrowthPixels(city);
            Draw(4,100,key+"-rural");
            var rural=GrowthPixels(city);
            assert(scene+" even a small folder gains three visible houses",Changed(first,rural)>900);
            Draw(96,100,key+"-village");
            var village=GrowthPixels(city);
            Draw(96,400_000_000_000,key+"-city");
            var urban=GrowthPixels(city);
            assert(scene+" visible increase when only file count changes",Changed(rural,village)>17_000);
            assert(scene+" visible growth when only logical bytes change",Changed(village,urban)>25_000);
            assert(scene+" no residential data targets or masked clicks",
                !city.Children.OfType<DiskMap.Glyph>().Any() && city.InputHitTest(scene==CityScene.Harbor ?
                    new Point(19,309) : new Point(19,68)) is not DiskMap.Glyph);
            Draw(96,100,key+"-revisit");
            assert(scene+" identical snapshot restores every background pixel",
                GrowthPixels(city).SequenceEqual(village));
        }
        city.Scenery=CityScene.River;
        RefreshDistricts(); UpdateLayout();
        if(originalMotion) GrowthPress(effects);
    }

    async Task CheckGrowthRescan(string directory, Action<string,bool> assert)
    {
        var originalMotion=motion;
        if (!motion) GrowthPress(effects);
        var path=Directory.CreateDirectory(Path.Combine(directory,"growth-"+Guid.NewGuid().ToString("N"))).FullName;
        await Load(path); UpdateLayout();
        assert("empty scan shows untouched ground",city.Development.Count==0 && !replayGrowth.IsEnabled && !city.Moving);
        // Real file enumeration, also exercising a folder with no child directories.
        var file=Path.Combine(path,"first.bin");
        File.WriteAllBytes(file,[1]);
        await Load(path); UpdateLayout();
        assert("loose file has a home in a flat root",city.Development.Homes==1 &&
            city.Development.Commerce==0 && city.Replaying && !CityVisible && city.Moving);
        city.EndGrowth();
        for(int i=1;i<12;i++) File.WriteAllBytes(Path.Combine(path,i+".bin"),[]);
        await Load(path); UpdateLayout();
        assert("same-byte rescan adds only homes and starts from previous map",
            city.Development.Homes==12 && city.Development.Commerce==0 &&
            city.Displayed.Count==1 && area.Bytes==1 && city.Replaying);
        for(int i=0;i<40 && city.Replaying;i++) await Task.Delay(75);
        assert("construction stops by itself at current totals",
            !city.Replaying && city.Displayed.Count==12 && current==area && city.Moving);
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Write)) stream.SetLength(10_000_000);
        await Load(path); UpdateLayout();
        assert("same-count rescan adds commerce and increases height",
            city.Development.Homes==12 && city.Development.Commerce==8 && city.Development.Height==20 &&
            city.Displayed.Count==12 && city.Replaying && area.Files==12 && area.Bytes==10_000_000);
        city.EndGrowth();
        await Load(path);
        assert("unchanged rescan is stationary",!city.Replaying && city.Displayed.Count==20);
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Write)) stream.SetLength(1);
        await Load(path);
        assert("reductions follow actual scan without replaying fake growth",
            city.Displayed.Count==12 && !city.Replaying);
        string branch=Directory.CreateDirectory(Path.Combine(path,"deep")).FullName;
        var sub=Directory.CreateDirectory(Path.Combine(branch,"child")).FullName;
        File.WriteAllBytes(Path.Combine(sub,"x.txt"),[1]);
        await Load(path); city.EndGrowth();
        var child=area.Directories[0].Directories[0];
        SelectFolder(child); UpdateLayout();
        assert("drilling down uses one parent scope for both house count and radar",
            current.Name=="child" && area.Name=="deep" && city.Displayed.Homes==1 && area.Files==1);
        GoBack();
        assert("navigation restores correct growth without rescan",
            city.Displayed.Homes==13 && !city.Replaying && growthMode.IsVisible);
        if(!originalMotion) GrowthPress(effects);
    }
}
