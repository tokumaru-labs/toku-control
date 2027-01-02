using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TokuControl;

// The background represents the *whole* map scope, including loose files and
// directories on other pages. These are decorative totals, never file targets.
internal readonly record struct CityGrowth(int Homes, int Commerce, int Height)
{
    public int Count => Homes + Commerce;
    internal const int MaxHomes = 136, MaxCommerce = 48;
    public static CityGrowth For(long files, long bytes)
    {
        if (files <= 0) return default;
        // One home per file to start. Beyond a village, keep room for the
        // difference between thousands and millions of files on a fixed map.
        int homes = files <= 64 ? (int)files :
            Math.Min(MaxHomes, 64 + (int)(14 * Math.Log10(1 + (files - 64) / 6d)));
        // Each tenfold increase in logical size adds about eight businesses.
        // Taller blocks appear at individual thresholds from MB to TB.
        int shops = Math.Min(MaxCommerce, (int)(8 * Math.Log10(1 + bytes / 1_000_000d)));
        int height = Math.Min(70, (int)(10 * Math.Log10(1 + bytes / 100_000d)));
        return new(homes, shops, height);
    }

    internal CityGrowth Toward(CityGrowth target, int percent)
    {
        int Blend(int a, int b) => a + (b - a) * percent / 100;
        return new(Blend(Homes,target.Homes), Blend(Commerce,target.Commerce), Blend(Height,target.Height));
    }
}

internal sealed partial class CitySprites
{
    internal System.Windows.Media.Imaging.BitmapSource Residence(int slot, bool night) =>
        Tile(night ? "HomesLit" : "Homes", slot, 4);
}

internal sealed partial class DiskMap
{
    internal bool GrowingCity { get; set; } = true;
    internal CityGrowth Development { get; private set; }
    internal CityGrowth Displayed { get; private set; }
    internal bool Replaying { get; private set; }
    internal Action? GrowthChanged { get; init; }
    CityGrowth startGrowth;
    static readonly DependencyProperty BuildPercent = DependencyProperty.Register(
        "BuildPercent", typeof(int), typeof(DiskMap), new PropertyMetadata(100, (d,e) =>
        {
            var map = (DiskMap)d;
            if (!map.Replaying) return;
            var next=map.startGrowth.Toward(map.Development, (int)e.NewValue);
            if (next!=map.Displayed) map.ShowDevelopment(next);
        }));

    // A bounded, on-demand WPF animation. Neither the scanner nor the file
    // controls are touched. Never leave an animated map at an interim value.
    internal void GrowFrom(CityGrowth from,bool live=false)
    {
        if (!running || !GrowingCity || Scenery == CityScene.Towers || Development.Count == 0 ||
            from == Development || from.Homes > Development.Homes || from.Commerce > Development.Commerce ||
            from.Height > Development.Height) return;
        EndGrowth();
        startGrowth = from;
        Replaying = true;
        ShowDevelopment(from);
        int added=Development.Count-from.Count;
        var time = live ? Math.Clamp(added*.035,.20,1.25) : Math.Clamp(added*.055,1.2,7);
        var build = new Int32Animation(0, 100, TimeSpan.FromSeconds(time)) { FillBehavior=FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(build, 12);
        build.Completed += (_,_) => EndGrowth();
        BeginAnimation(BuildPercent,build);
    }

    void ShowDevelopment(CityGrowth value)
    {
        Displayed = value;
        InvalidateVisual();
        GrowthChanged?.Invoke();
    }

    internal void EndGrowth()
    {
        if (!Replaying) return;
        Replaying = false;
        BeginAnimation(BuildPercent,null);
        ShowDevelopment(Development);
    }
}
