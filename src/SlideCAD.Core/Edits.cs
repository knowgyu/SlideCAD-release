namespace SlideCAD.Core;

public static class Edits
{
    // FR-23, FR-28: what to write to PowerPoint when the number of `dimension` becomes `value`.
    // Sizes keep the top-left corner, like PowerPoint's Size box: only Width or Height is written.
    public static ShapeChange[] Plan(IReadOnlyList<ShapeBox> selection, Dimension dimension, Length value, MeasureSystem system, bool all = false)
    {
        if (dimension.Measure is Measure.Gap or Measure.RowGap && Grid.TryFrom(selection) is { } grid)
            return GridEdit.Plan(grid, dimension, value, system, all);
        if (dimension.Measure == Measure.Gap)
            return GapEdit.Plan(Row.TryFrom(selection)!, dimension.Index, value, system, all);

        var box = selection.Single();
        double v = value.Pt;
        var change = dimension.Measure switch
        {
            Measure.Width => new ShapeChange(box.Key, Width: v),
            Measure.Height => new ShapeChange(box.Key, Height: v),
            Measure.Diameter => new ShapeChange(box.Key, Width: v, Height: v),
            Measure.Length => Scale(box, v / dimension.Value.Pt),
            Measure.Left => new ShapeChange(box.Key, Left: v),
            Measure.Top => new ShapeChange(box.Key, Top: v),
            _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
        };
        return Changes(box, change) ? [change] : [];
    }

    static ShapeChange Scale(ShapeBox box, double factor) =>
        double.IsFinite(factor) ? new ShapeChange(box.Key, Width: box.Width * factor, Height: box.Height * factor) : new ShapeChange(box.Key);

    // PowerPoint stores floats: a change that rounds to the stored value writes nothing.
    static bool Changes(ShapeBox box, ShapeChange change) =>
        Differs(change.Left, box.Left) || Differs(change.Top, box.Top) || Differs(change.Width, box.Width) || Differs(change.Height, box.Height);

    static bool Differs(double? wanted, double stored) => wanted is { } w && (float)w != (float)stored;

    // FR-24, FR-28: true when `changes` only touch what the selection allows. Checked again on the
    // PowerPoint thread right before writing.
    public static bool Check(IReadOnlyList<ShapeBox> selection, IReadOnlyList<ShapeChange> changes)
    {
        if (changes.Any(c => !Finite(c.Left) || !Finite(c.Top) || !Finite(c.Width) || !Finite(c.Height))) return false;

        if (selection.Count == 1)
        {
            var box = selection[0];
            bool resizable = box.Kind != ShapeKind.Frame;
            return box.Rotation == 0 && changes.All(c =>
                c.Key == box.Key
                && (resizable || (c.Width == null && c.Height == null))
                && c.Width is not < 0 && c.Height is not < 0);
        }

        if (Row.TryFrom(selection) is not { } row)
            return Grid.TryFrom(selection) is { } grid && GridEdit.Check(grid, changes);
        var movable = row.Boxes.Skip(1).Select(b => b.Key).ToHashSet();
        return changes.All(c =>
            movable.Contains(c.Key) && c.Width == null && c.Height == null
            && (row.Horizontal ? c.Left != null && c.Top == null : c.Top != null && c.Left == null));
    }

    static bool Finite(double? value) => value is not { } v || float.IsFinite((float)v);
}
