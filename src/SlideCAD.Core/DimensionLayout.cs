namespace SlideCAD.Core;

// One dimension line along the row axis, from Start to End, drawn at Cross on the other axis (points).
public readonly record struct DimensionLine(double Start, double End, double Cross)
{
    // A zero gap has no line, only the number.
    public bool DrawLine => End > Start;

    // The number moves beside the line when the gap is narrower than the label.
    public bool Outside(double labelSpan) => DrawLine && End - Start < labelSpan;
}

public static class DimensionLayout
{
    // FR-10, FR-12: one line per gap. It runs through the middle of the span both shapes share on
    // the cross axis, or halfway between their centres when they share none.
    public static DimensionLine[] For(Row row)
    {
        bool horizontal = row.Horizontal;
        bool cross = !horizontal;
        return row.Boxes.Zip(row.Boxes.Skip(1), (a, b) =>
        {
            double sharedLow = Math.Max(a.Start(cross), b.Start(cross));
            double sharedHigh = Math.Min(a.End(cross), b.End(cross));
            double at = sharedLow <= sharedHigh
                ? (sharedLow + sharedHigh) / 2
                : (a.Mid(cross) + b.Mid(cross)) / 2;
            return new DimensionLine(a.End(horizontal), Math.Max(a.End(horizontal), b.Start(horizontal)), at);
        }).ToArray();
    }
}
