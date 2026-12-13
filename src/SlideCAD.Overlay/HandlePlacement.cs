using System.Windows;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SlideCAD.PowerPoint.Tests")]

namespace SlideCAD.Overlay;

internal static class HandlePlacement
{
    // All rectangles are physical pixels. Use the selection already read by the link (0 COM calls).
    internal static Rect Find(Rect pane, Rect box, double? textRight, double scale, Rect[] labels)
    {
        double width = Math.Round(36 * scale), height = Math.Round(28 * scale);
        if (pane.Width < width || pane.Height < height) return Rect.Empty;
        double gap = Math.Round(8 * scale);
        double x = Math.Clamp(Math.Round(textRight ?? box.Right) + gap, pane.Left, pane.Right - width);
        // A text span can end directly over the 14 DIP width dimension.
        double clearance = textRight.HasValue || x < box.Right ? Math.Round(22 * scale) : gap;
        Rect Free(double left, double top)
        {
            Rect r = new(left, top, width, height);
            if (!pane.Contains(r) || box.IntersectsWith(r)) return Rect.Empty;
            foreach (var label in labels)
                if (Rect.Inflate(label, 3 * scale, 3 * scale).IntersectsWith(r)) return Rect.Empty;
            return r;
        }

        double below = Math.Ceiling(box.Bottom) + clearance;
        double above = Math.Floor(box.Top) - clearance - height;
        double right = Math.Ceiling(box.Right) + gap;
        double left = Math.Floor(box.Left) - gap - width;
        double sideY = Math.Clamp(Math.Round(box.Bottom) - height, pane.Top, pane.Bottom - height);
        Rect result = Free(x, below);
        if (result.IsEmpty) result = Free(x, below + Math.Round(16 * scale));
        // Leave room for the button row when the opposite edge has more space.
        double row = Math.Ceiling(36 * scale);
        if (result.IsEmpty || pane.Bottom - result.Bottom < row)
        {
            var upper = Free(x, above);
            if (result.IsEmpty || (!upper.IsEmpty && upper.Top - pane.Top >= row)) result = upper;
        }
        if (result.IsEmpty) result = Free(right, sideY);
        if (result.IsEmpty) result = Free(left, sideY);
        return result;
    }
}
