namespace SlideCAD.Core;

public static class GridEdit
{
    public static ShapeChange[] Plan(Grid grid, Dimension d, Length value, MeasureSystem system, bool all)
    {
        if (d.Measure == Measure.Gap) return GapEdit.Plan(grid.Rows[d.Band], d.Index, value, system, all);
        if (d.Measure != Measure.RowGap) return [];
        double shift = value.Pt - grid.Bands.Gaps[d.Index].Pt;
        bool h = grid.Bands.Horizontal;
        return grid.Rows[d.Index+1].Boxes.Where(b => (float)b.Start(h) != (float)(b.Start(h)+shift))
            .Select(b => h ? new ShapeChange(b.Key,Left:b.Left+shift) : new ShapeChange(b.Key,Top:b.Top+shift)).ToArray();
    }

    internal static bool Check(Grid grid, IReadOnlyList<ShapeChange> changes)
    {
        if (changes.Count == 0) return true;
        if (changes.Any(c => c.Width != null || c.Height != null)) return false;
        bool h = grid.Bands.Horizontal;
        double? Along(ShapeChange c) => h ? c.Left : c.Top;
        if (changes.All(c => Along(c) == null))
            return grid.Rows.Any(r => r.Boxes.Count > 1 && Edits.Check(r.Boxes,changes));
        foreach (var row in grid.Rows.Skip(1))
        {
            var first = row.Boxes[0];
            if (changes.FirstOrDefault(c => c.Key == first.Key) is var c && Along(c) is double start)
            {
                double shift = start-first.Start(h);
                if (row.Boxes.Count == changes.Count && row.Boxes.All(b => changes.Any(m => m.Key == b.Key &&
                    (h ? m.Top : m.Left) == null && (float?)Along(m) == (float)(b.Start(h)+shift)))) return true;
            }
        }
        return false;
    }
}
