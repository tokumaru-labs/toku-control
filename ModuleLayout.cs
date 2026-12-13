using System.Windows;

namespace TokuControl;

// Physical pixels on the console monitor. Modules keep a single right column.
public static class ModuleLayout
{
    // The arranged stack has a deliberate gutter, so its windows count as attached.
    public const double GapDip = 12;
    public static bool Attached(Rect console, Rect module, double gap)
    {
        if (console.Width <= 0 || console.Height <= 0 || module.Width <= 0 || module.Height <= 0) return false;
        double overlapX = Math.Min(console.Right, module.Right) - Math.Max(console.Left, module.Left);
        double overlapY = Math.Min(console.Bottom, module.Bottom) - Math.Max(console.Top, module.Top);
        return (overlapX > 0 && overlapY >= -gap) || (overlapY > 0 && overlapX >= -gap);
    }
    // A restored main window can be clamped to a smaller work area. Only translate
    // modules that touched it when saved. A parked module owns its screen coordinates.
    public static WindowPosition Restore(WindowPosition main, WindowPosition module, Rect actual, double scale)
    {
        if (main.Width is not > 0 || main.Height is not > 0 || module.Width is not > 0 || module.Height is not > 0)
            return module;
        double old = main.Scale is > 0 and <= 10 ? main.Scale.Value : scale;
        double oldModule = module.Scale is > 0 and <= 10 ? module.Scale.Value : old;
        var before = new Rect(main.X, main.Y, Math.Round(main.Width.Value * old), Math.Round(main.Height.Value * old));
        var frame = new Rect(module.X, module.Y, Math.Round(module.Width.Value * oldModule), Math.Round(module.Height.Value * oldModule));
        if (!Attached(before, frame, Math.Ceiling(GapDip * old))) return module;

        double Axis(double start, double end, double near, double far, double nextStart, double nextEnd)
        {
            double offset = start >= far ? start - far : start - near;
            double origin = start >= far ? nextEnd : nextStart;
            // An adjacent monitor can have a different DPI. Keep the module's
            // physical extent there, including when the main window is clamped.
            double Gutter(double gap) => Math.Min(Math.Ceiling(GapDip * scale), Math.Round(gap * scale / old));
            if (end <= near)
            {
                double extent = oldModule == old ? Math.Round((end - start) * scale / old) : end - start;
                return nextStart - Gutter(near - end) - extent;
            }
            return origin + (start >= far ? Gutter(offset) : Math.Round(offset * scale / old));
        }
        return module with
        {
            X = Axis(frame.Left, frame.Right, before.Left, before.Right, actual.Left, actual.Right),
            Y = Axis(frame.Top, frame.Bottom, before.Top, before.Bottom, actual.Top, actual.Bottom)
        };
    }

    public sealed record Plan(string Mode, IReadOnlyDictionary<string, Rect> Frames);
    public static Plan? Calculate(Rect work, Point anchor, Size main, Size minimumMain,
        IReadOnlyList<(string Key, Size Size)> modules, double gap)
    {
        if (work.IsEmpty || modules.Count == 0) return null;
        double columnWidth = modules.Max(m => m.Size.Width);
        double stackHeight = modules.Sum(m => m.Size.Height) + (modules.Count - 1) * gap;
        double width = Math.Min(main.Width, work.Width - columnWidth - gap);
        double height = Math.Min(Math.Max(main.Height, stackHeight), work.Height);
        if (width < minimumMain.Width || height < minimumMain.Height || stackHeight > height) return null;
        double x = Math.Floor(Math.Clamp(anchor.X, work.Left, work.Right - width - gap - columnWidth));
        double y = Math.Floor(Math.Clamp(anchor.Y, work.Top, work.Bottom - height));
        var frames = new Dictionary<string, Rect> { ["main"] = new(x, y, width, height) };
        double top = y;
        for (int i = 0; i < modules.Count; i++)
        {
            var module = modules[i];
            // With all three visible, fill the outline down to the console bottom.
            double h = module.Size.Height + (modules.Count == 3 && i == modules.Count - 1 ? height - stackHeight : 0);
            frames[module.Key] = new(x + width + gap, top, columnWidth, h);
            top += h + gap;
        }
        return new("STACK", frames);
    }
}
