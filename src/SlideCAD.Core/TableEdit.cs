namespace SlideCAD.Core;

public readonly record struct TableChange(bool Column, int Index, double Size);

public static class TableEdit
{
    public static TableChange[] Plan(TableGrid grid, bool column, TableRange range, Length? value)
    {
        int first = column ? range.Column : range.Row;
        int last = column ? range.LastColumn : range.LastRow;
        var sizes = column ? grid.Widths : grid.Heights;
        if (range.Merged || first < 0 || first >= last || last >= sizes.Length) return [];
        var target = value ?? new Length(sizes[first..(last+1)].Average());
        return Enumerable.Range(first,last-first+1).SelectMany(i => Plan(grid,column,i,target)).ToArray();
    }

    public static TableChange[] Plan(TableGrid grid, bool column, int index, Length value)
    {
        var sizes = column ? grid.Widths : grid.Heights;
        if (index < 0 || index >= sizes.Length || !float.IsFinite((float)value.Pt) || value.Pt <= 0 ||
            (float)value.Pt == (float)sizes[index]) return [];
        return [new(column,index,value.Pt)];
    }
}
