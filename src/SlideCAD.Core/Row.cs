namespace SlideCAD.Core;

// What a lone selected shape is measured as (FR-06). Line runs from top-left to bottom-right of
// its box (or is flat or upright), RisingLine from bottom-left to top-right. Frame: a group, table,
// chart or SmartArt, whose size is shown but not edited.
public enum ShapeKind { Box, Oval, Line, RisingLine, Frame }

// A selected shape's bounding box in slide points. Key is PowerPoint's shape Id.
public readonly record struct ShapeBox(int Key, double Left, double Top, double Width, double Height, double Rotation, ShapeKind Kind = ShapeKind.Box)
{
    // Edges along one axis: horizontal = true reads Left/Width, false reads Top/Height.
    public double Start(bool horizontal) => horizontal ? Left : Top;
    public double End(bool horizontal) => Start(horizontal) + (horizontal ? Width : Height);
    public double Mid(bool horizontal) => (Start(horizontal) + End(horizontal)) / 2;
}

// Shapes laid out in one line without overlapping, sorted along that line, with the gap after each.
public sealed record Row(bool Horizontal, IReadOnlyList<ShapeBox> Boxes, IReadOnlyList<Length> Gaps)
{
    const int MinShapes = 2;
    const int MaxShapes = 20;
    // Neighbours may overlap by this much and still count as touching (gap 0).
    const double OverlapTolerance = 0.010000001;

    // FR-03, FR-04: null when the selection is not a row we measure.
    public static Row? TryFrom(IEnumerable<ShapeBox> selection)
    {
        var boxes = selection.ToArray();
        if (boxes.Length is < MinShapes or > MaxShapes) return null;
        if (boxes.Any(b => b.Rotation != 0)) return null;

        // When both axes qualify, the one where the shape centres spread more wins.
        bool preferHorizontal = Spread(boxes, true) >= Spread(boxes, false);
        foreach (bool horizontal in new[] { preferHorizontal, !preferHorizontal })
        {
            var sorted = boxes.OrderBy(b => b.Start(horizontal)).ThenBy(b => b.End(horizontal)).ToArray();
            var gaps = sorted.Zip(sorted.Skip(1), (a, b) => b.Start(horizontal) - a.End(horizontal)).ToArray();
            if (gaps.All(g => g >= -OverlapTolerance))
                return new Row(horizontal, sorted, gaps.Select(g => new Length(Math.Max(0, g))).ToArray());
        }
        return null;
    }

    static double Spread(ShapeBox[] boxes, bool horizontal) =>
        boxes.Max(b => b.Mid(horizontal)) - boxes.Min(b => b.Mid(horizontal));

    // Even means every gap shows the same text, so it matches what the user reads on screen.
    public bool IsEven(MeasureSystem system) =>
        Gaps.Select(g => LengthText.Format(g, system)).Distinct().Count() == 1;
}
