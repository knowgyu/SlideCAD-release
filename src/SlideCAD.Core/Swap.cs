namespace SlideCAD.Core;

public static class Swap
{
    public static ShapeChange[] Plan(ShapeBox a, ShapeBox b)
    {
        if (a.Rotation != 0 || b.Rotation != 0 || a.Key == b.Key) return [];
        var row = Row.TryFrom([a, b]);
        // FR-72: separated on both axes means diagonal, even if v1 can measure a gap.
        if (row == null || a.End(!row.Horizontal) <= b.Start(!row.Horizontal)
            || b.End(!row.Horizontal) <= a.Start(!row.Horizontal))
            return [new(a.Key, b.Left, b.Top), new(b.Key, a.Left, a.Top)];
        var first = row.Boxes[0];
        var last = row.Boxes[1];
        double next = first.Start(row.Horizontal) + row.Gaps[0].Pt + (row.Horizontal ? last.Width : last.Height);
        return [new(first.Key,row.Horizontal?next:last.Left,row.Horizontal?last.Top:next),
                new(last.Key,first.Left,first.Top)];
    }
}
