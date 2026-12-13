namespace SlideCAD.Core;

// New values for one shape's properties, in points. Null properties are left as they are.
public readonly record struct ShapeChange(int Key, double? Left = null, double? Top = null, double? Width = null, double? Height = null);

public static class GapEdit
{
    // FR-23, FR-24: the reference shape (first in the row) never moves. An even row takes the new
    // value for every gap; otherwise only the edited gap changes and the shapes after it shift
    // together, keeping the other gaps.
    public static ShapeChange[] Plan(Row row, int gapIndex, Length value, MeasureSystem system, bool all = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(gapIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(gapIndex, row.Gaps.Count);

        bool editAll = all || row.IsEven(system);
        bool horizontal = row.Horizontal;
        var moves = new List<ShapeChange>();
        double shift = 0;
        for (int i = 1; i < row.Boxes.Count; i++)
        {
            var previous = row.Boxes[i - 1];
            var box = row.Boxes[i];
            if (editAll || gapIndex == i - 1)
                shift += previous.End(horizontal) + value.Pt - box.Start(horizontal);

            double target = box.Start(horizontal) + shift;
            // Skip shapes whose stored (float) position would not change.
            if ((float)target != (float)box.Start(horizontal))
                moves.Add(horizontal ? new ShapeChange(box.Key, Left: target) : new ShapeChange(box.Key, Top: target));
        }
        return moves.ToArray();
    }
}
