namespace SlideCAD.Core;

public sealed record Grid(Row[] Rows, Row Bands)
{
    public static Grid? TryFrom(IReadOnlyList<ShapeBox> boxes)
    {
        if (boxes.Count is < 2 or > 20 || boxes.Any(b => b.Rotation != 0) || Row.TryFrom(boxes) != null) return null;
        bool ambiguous = false;
        var horizontal = Group(true);
        return horizontal ?? (ambiguous ? null : Group(false));

        Grid? Group(bool h)
        {
            var groups = new List<List<ShapeBox>>();
            bool Together(ShapeBox a, ShapeBox b) =>
                Math.Min(a.End(!h), b.End(!h)) - Math.Max(a.Start(!h), b.Start(!h)) >=
                Math.Min(a.End(!h)-a.Start(!h), b.End(!h)-b.Start(!h))/2;
            foreach (var bridge in boxes)
            {
                var peers = boxes.Where(b => Together(bridge,b)).ToArray();
                if (peers.Any(a => peers.Any(b => a.End(!h) <= b.Start(!h) && a.End(h) > b.Start(h) && b.End(h) > a.Start(h))))
                {
                    ambiguous = true;
                    return null;
                }
            }
            foreach (var b in boxes.OrderBy(b => b.Start(!h)).ThenBy(b => b.Key))
            {
                if (groups.Count == 0 || !groups[^1].Any(a => Together(a,b))) groups.Add([]);
                groups[^1].Add(b);
            }
            if (groups.Count < 2) return null;
            var rows = new List<Row>();
            var bounds = new List<ShapeBox>();
            foreach (var group in groups)
            {
                if (group.Any(a => groups.Any(other => other != group && other.Any(b => Together(a,b)))))
                {
                    ambiguous = true;
                    return null;
                }
                var row = group.Count == 1 ? new Row(h, group, []) : Row.TryFrom(group);
                if (row == null || row.Horizontal != h) return null;
                rows.Add(row);
                double x = group.Min(b => b.Left), y = group.Min(b => b.Top);
                bounds.Add(new(bounds.Count, x, y, group.Max(b => b.End(true))-x, group.Max(b => b.End(false))-y, 0));
            }
            var gaps = bounds.Zip(bounds.Skip(1), (a,b) => new Length(b.Start(!h)-a.End(!h))).ToArray();
            return gaps.Any(g => g.Pt < 0) ? null : new(rows.ToArray(), new(!h,bounds,gaps));
        }
    }
}
