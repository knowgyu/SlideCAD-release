namespace SlideCAD.Core;

public static class Offsets
{
    public static IEnumerable<Dimension> For(Row row, MeasureSystem system)
    {
        bool h = row.Horizontal;
        for (int i = 0; i < row.Gaps.Count; i++)
        {
            var a = row.Boxes[i];
            var b = row.Boxes[i+1];
            double At(ShapeBox box, int edge) => edge switch
            {
                -1 => box.Start(!h), 0 => box.Mid(!h), _ => box.End(!h)
            };
            int edge = Enumerable.Range(-1,3).MinBy(k => Math.Abs(At(a,k)-At(b,k)));
            double x = At(a,edge), y = At(b,edge);
            var value = new Length(Math.Abs(x-y));
            if (LengthText.Format(value, system) == LengthText.Format(default, system)) continue;
            bool first = edge == 1 ? x > y : x < y;
            double cross = first ? b.Start(h) : a.End(h);
            int side = edge == 1 ? 1 : -1;
            yield return new(Measure.Offset,i,!h,Math.Min(x,y),Math.Max(x,y),cross,0,value,false,
                h ? (0,side) : (side,0), Guide: first ? a.End(h) : b.Start(h), Edge: edge);
        }
    }
}
