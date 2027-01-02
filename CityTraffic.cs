using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TokuControl;

internal sealed partial class DiskMap
{
    // One retained, non-interactive drawing per scene. It moves in map space.
    // Keep the clock across selections so a folder click cannot rewind traffic.
    readonly Stopwatch routeTime=new();
    (TranslateTransform Position, DoubleAnimationUsingKeyFrames X, DoubleAnimationUsingKeyFrames Y, bool Rail)? route;
    Point? parkedBoat,parkedTrain;

    void MoveTraffic(bool run)
    {
        if (route is not { } track) return;
        if (run) routeTime.Start(); else routeTime.Stop();
        void Axis(DependencyProperty property, DoubleAnimationUsingKeyFrames frames)
        {
            if (!run)
            {
                double value=(double)track.Position.GetValue(property);
                track.Position.BeginAnimation(property,null);
                track.Position.SetValue(property,value);
                return;
            }
            var start=(routeTime.Elapsed.TotalSeconds+(track.Rail ? 14.1 : 10.5))%frames.Duration.TimeSpan.TotalSeconds;
            frames.BeginTime=TimeSpan.FromSeconds(-start);
            track.Position.BeginAnimation(property,frames);
        }
        Axis(TranslateTransform.XProperty,track.X);
        Axis(TranslateTransform.YProperty,track.Y);
        if (!run)
        {
            // A live redraw with FX off must leave each vehicle where it stopped.
            var point=new Point(track.Position.X,track.Position.Y);
            if (track.Rail) parkedTrain=point; else parkedBoat=point;
        }
    }

    void DrawTraffic()
    {
        bool rail=Scenery==CityScene.Harbor;
        // The pier, station and catenary poles go in front of the vehicle.
        var visible=new GeometryGroup();
        void Gap(int x,int end) => visible.Children.Add(new RectangleGeometry(new Rect(x,0,end-x,Height)));
        if (rail)
        {
            Gap(0,18); Gap(22,71); Gap(76,100); Gap(205,263); Gap(268,353);
            Gap(358,418); Gap(424,481); Gap(487,575); Gap(581,624);
        }
        else { Gap(0,69); Gap(108,290); Gap(334,501); Gap(518,624); }
        visible.Freeze();
        var corridor=new Canvas { Width=Width,Height=Height,IsHitTestVisible=false,Clip=visible };
        var start=rail ? parkedTrain??new Point(290,166) : parkedBoat??new Point(187,254);
        var position=new TranslateTransform(start.X,start.Y);
        var vehicle=new Pad
        {
            Width=rail ? 174 : 32, Height=rail ? 20 : 14, RenderTransform=position,
            Paint=rail ? PaintTrain : PaintBoat
        };
        RenderOptions.SetEdgeMode(vehicle,EdgeMode.Aliased);
        corridor.Children.Add(vehicle);
        Children.Add(corridor);

        DoubleAnimationUsingKeyFrames Track()
        {
            var t=new DoubleAnimationUsingKeyFrames { RepeatBehavior=RepeatBehavior.Forever,
                Duration=TimeSpan.FromSeconds(rail ? 22 : 32) };
            Timeline.SetDesiredFrameRate(t,rail ? 16 : 12);
            return t;
        }
        var x=Track(); var y=Track();
        void Waypoint(double seconds,int px,int py,KeySpline? ease=null)
        {
            var time=KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));
            x.KeyFrames.Add(ease==null ? new LinearDoubleKeyFrame(px,time) : new SplineDoubleKeyFrame(px,time,ease));
            y.KeyFrames.Add(new LinearDoubleKeyFrame(py,time));
        }
        if (rail)
        {
            Waypoint(0,-176,166); Waypoint(3.5,8,166);
            Waypoint(6,66,166,new KeySpline(.3,.65,.62,1)); // coast to the platform
            Waypoint(8,66,166);
            Waypoint(11,139,166,new KeySpline(.42,0,.72,.42));
            Waypoint(21,630,166); Waypoint(22,630,166);
        }
        else
        {
            Waypoint(0,-34,221); Waypoint(6,94,223); Waypoint(9,156,245);
            Waypoint(13,242,265); Waypoint(19,371,270); Waypoint(24,475,240);
            Waypoint(27,538,228); Waypoint(32,640,204);
        }
        route=(position,x,y,rail);
    }

    static readonly Brush carriage=Retro.Brush("#FF9F22"), roofMetal=Retro.Brush("#9CABC0"),
        railGlass=Retro.Brush("#173865"), reflection=Retro.Brush("#44ADF8"), hull=Retro.Brush("#F64B2D");

    static void PaintTrain(DrawingContext g)
    {
        for(int car=0;car<3;car++)
        {
            int x=car*58;
            Box(g,black,x+4,16,49,3);
            Box(g,black,x,4,58,11);
            Box(g,black,x+1,2,56,15);
            Box(g,roofMetal,x+2,3,54,4);
            Box(g,signWhite,x+3,3,52,1);
            for(int unit=0;unit<3;unit++) Box(g,railGlass,x+7+unit*16,4,10,2);
            Box(g,carriage,x+2,7,54,9);
            Box(g,lamp,x+2,7,54,1);
            Box(g,hull,x+2,15,54,1);
            for(int window=0;window<7;window++)
            {
                int left=x+5+window*7;
                Box(g,railGlass,left,9,5,4);
                Box(g,reflection,left,9,4,1);
                if(window is 1 or 5) Box(g,railGlass,left-1,13,1,3);
            }
            if(car==2) { Box(g,railGlass,x+52,8,4,5); Box(g,lamp,x+54,13,3,2); }
        }
    }

    static void PaintBoat(DrawingContext g)
    {
        Box(g,reflection,1,9,29,3);
        Box(g,signWhite,5,10,8,1); Box(g,signWhite,1,8,5,1); Box(g,signWhite,3,12,6,1);
        Box(g,black,10,6,21,4); Box(g,black,12,9,16,2);
        Box(g,hull,12,8,16,2); Box(g,signWhite,11,6,19,2);
        Box(g,black,15,2,10,4); Box(g,signWhite,16,2,8,4); Box(g,railGlass,17,4,6,2);
        Box(g,hull,16,1,7,2); Box(g,lamp,24,4,2,2);
    }
}
