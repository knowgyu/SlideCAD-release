namespace SlideCAD.Core;

// Zero-based inclusive cell indices. Coordinates passed to CellAt are relative to the table.
public sealed record TableRange(int Row, int Column, int LastRow, int LastColumn, bool Merged = false);

public sealed record TableGrid(double Left, double Top, double[] Widths, double[] Heights)
{
    public TableRange? CellAt(double x, double y)
    {
        static int Index(double position, double[] lengths)
        {
            if (!double.IsFinite(position) || position < 0) return -1;
            for (int i=0; i<lengths.Length; i++)
            {
                position -= lengths[i];
                if (position < 0) return i;
            }
            return -1;
        }
        int r = Index(y,Heights), c = Index(x,Widths);
        return r < 0 || c < 0 ? null : new(r,c,r,c);
    }

    public TableRange? RangeAt(double x, double y, double width, double height)
    {
        if (!(width > 0 && height > 0) || CellAt(x,y) is not { } first ||
            CellAt(Math.BitDecrement(x+width),Math.BitDecrement(y+height)) is not { } last ||
            first == last) return null;
        return first with { LastRow=last.Row, LastColumn=last.Column };
    }

    public TableRange? Resolve(double x, double y, double width, double height)
    {
        const double tolerance = .01;
        static int End(double[] lengths, int i, double size)
        {
            for (; i<lengths.Length; i++)
            {
                size -= lengths[i];
                if (Math.Abs(size) <= tolerance) return i;
                if (size < 0) break;
            }
            return -1;
        }
        var start = CellAt(x+tolerance,y+tolerance);
        if (start == null || Math.Abs(Widths.Take(start.Column).Sum()-x) > tolerance ||
            Math.Abs(Heights.Take(start.Row).Sum()-y) > tolerance) return null;
        int r = End(Heights,start.Row,height), c = End(Widths,start.Column,width);
        return r < 0 || c < 0 ? null : new(start.Row,start.Column,r,c,r != start.Row || c != start.Column);
    }

    public Dimension[] Dimensions(TableRange? range)
    {
        var result = new List<Dimension>();
        void Axis(bool column, double[] lengths, double origin, double cross, int first, int last)
        {
            double at = origin + lengths.Take(first).Sum();
            for (int i=first; i<=last; i++)
            {
                double size = range is { Merged:true } ? lengths.Skip(first).Take(last-first+1).Sum() : lengths[i];
                result.Add(new(column ? Measure.ColumnWidth : Measure.RowHeight,i,column,at,at+size,cross,
                    column ? -1 : 1,new(size),range?.Merged != true));
                at += size;
                if (range?.Merged == true) break;
            }
        }
        Axis(true,Widths,Left,Top,range?.Column ?? 0,range?.LastColumn ?? Widths.Length-1);
        Axis(false,Heights,Top,Left+Widths.Sum(),range?.Row ?? 0,range?.LastRow ?? Heights.Length-1);
        return result.ToArray();
    }
}
