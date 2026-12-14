using static SlideCAD.Overlay.Theme;
using System.Windows;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SlideCAD.PowerPoint.Tests")]

namespace SlideCAD.Overlay;

internal static class HandlePlacement
{
    // All rectangles are physical pixels. Use the selection already read by the link (0 COM calls).
    // In a table the handle follows the hand: below the selected text, or below the mouse
    // when the whole table is selected. It may cover other cells, never a label.
    internal static Rect Find(Rect pane, Rect box, double? textRight, double scale, Rect[] labels,
        Rect? tableText = null, Point? tableCursor = null)
    {
        double width = Math.Round(HandleWidth * scale), height = Math.Round(HandleHeight * scale);
        if (pane.Width < width || pane.Height < height) return Rect.Empty;
        double gap = Math.Round(Gap * scale);
        double x = Math.Clamp(Math.Round(textRight ?? box.Right) + gap, pane.Left, pane.Right - width);
        // A text span can end directly over the 14 DIP width dimension.
        double clearance = textRight.HasValue || x < box.Right ? Math.Round(Clearance * scale) : gap;
        Rect Free(double left, double top)
        {
            Rect r = new(left, top, width, height);
            if (!pane.Contains(r) || box.IntersectsWith(r)) return Rect.Empty;
            foreach (var label in labels)
                if (Rect.Inflate(label, LabelMargin * scale, LabelMargin * scale).IntersectsWith(r)) return Rect.Empty;
            return r;
        }

        double below = Math.Ceiling(box.Bottom) + clearance;
        double above = Math.Floor(box.Top) - clearance - height;
        double right = Math.Ceiling(box.Right) + gap;
        double left = Math.Floor(box.Left) - gap - width;
        double sideY = Math.Clamp(Math.Round(box.Bottom) - height, pane.Top, pane.Bottom - height);
        Rect Near(double left, double top)
        {
            Rect r = new(Math.Clamp(Math.Round(left), pane.Left, pane.Right - width),
                Math.Clamp(Math.Round(top), pane.Top, pane.Bottom - height), width, height);
            foreach (var label in labels)
                if (Rect.Inflate(label, LabelMargin * scale, LabelMargin * scale).IntersectsWith(r)) return Rect.Empty;
            return r;
        }
        if (tableText is Rect text)
        {
            // Under the end of the selected text; above it when the line below is taken.
            var near = Near(text.Right - width / 2, Math.Ceiling(text.Bottom) + gap);
            if (near.IsEmpty || near.IntersectsWith(text)) near = Near(text.Right - width / 2, Math.Floor(text.Top) - gap - height);
            if (!near.IsEmpty && !near.IntersectsWith(text)) return near;
        }
        if (tableCursor is Point c)
        {
            // Clear of the arrow pointer, which hangs about 20 DIP below its hot spot.
            var near = Near(c.X + gap, c.Y + Math.Round(CursorClearance * scale));
            if (!near.IsEmpty) return near;
        }
        Rect result = Free(x, below);
        if (result.IsEmpty) result = Free(x, below + Math.Round(Reserve * scale));
        // Leave room for the button row when the opposite edge has more space.
        double row = Math.Ceiling(HandleWidth * scale);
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
