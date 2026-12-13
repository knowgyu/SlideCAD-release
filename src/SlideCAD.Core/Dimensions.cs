namespace SlideCAD.Core;

public enum Measure { Gap, Width, Height, Diameter, Length, Left, Top, Offset, RowGap, Angle, ColumnWidth, RowHeight }

// One number on screen, in slide points. The line runs along one axis from Start to End at Cross
// on the other axis. Offset moves it a fixed screen distance off the shape (+1 down or right,
// -1 up or left), joined to the shape by extension lines. Index is the gap number for gaps.
// Beside is set for a number with no line of its own (a line's length): the screen direction,
// each part -1, 0 or +1, the number moves from its point so the shape does not run through it.
public sealed record Dimension(
    Measure Measure, int Index, bool Horizontal, double Start, double End, double Cross, int Offset, Length Value, bool Editable,
    (int X, int Y) Beside = default, int Band = 0, double Guide = 0, int Edge = 0)
{
    // A zero distance has no line, only the number.
    public bool DrawLine => End > Start;

    // The number moves beside the line when the line is shorter than the label.
    public bool Outside(double labelSpan) => DrawLine && End - Start < labelSpan;

    public string Text(MeasureSystem system) =>
        Measure == Measure.Angle ? FormattableString.Invariant($"∠ {Value.Pt:F1}°") :
        Measure == Measure.Offset ? (Horizontal ? "↔ " : "↕ ") + LengthText.Filter(LengthText.Format(Value, system)) :
        (Measure == Measure.Diameter ? "⌀" : "") + LengthText.Format(Value, system);
}

public static class Dimensions
{
    // Width and height closer than this make an oval a circle.
    const double RoundTolerance = 0.005;

    // FR-04, FR-06, FR-07, FR-10: one shape shows its size and slide position, two or more show
    // the gaps of their row. Anything else shows nothing.
    public static Dimension[] For(IReadOnlyList<ShapeBox> selection, MeasureSystem units = MeasureSystem.Metric)
    {
        if (selection.Count == 1) return ForShape(selection[0]);
        if (Row.TryFrom(selection) is { } row) return ForRow(row,0).ToArray();
        if (Grid.TryFrom(selection) is not { } grid) return [];
        return grid.Rows.SelectMany(ForRow).Concat(Lines(grid.Bands,Measure.RowGap,0)).ToArray();

        IEnumerable<Dimension> ForRow(Row r, int band) =>
            Lines(r,Measure.Gap,band).Concat(Offsets.For(r,units).Select(d => d with { Band=band }));

        static IEnumerable<Dimension> Lines(Row r, Measure kind, int band) =>
            DimensionLayout.For(r).Select((line,i) => new Dimension(kind,i,r.Horizontal,line.Start,
                line.End,line.Cross,0,r.Gaps[i],true,Band:band));
    }

    // FR-18: size below and to the right of the shape, position from the slide's left and top edges.
    static Dimension[] ForShape(ShapeBox box)
    {
        if (box.Rotation != 0) return [];
        double right = box.Left + box.Width;
        double bottom = box.Top + box.Height;
        double middleX = box.Left + box.Width / 2;
        double middleY = box.Top + box.Height / 2;
        bool resizable = box.Kind != ShapeKind.Frame;

        var size = new List<Dimension>();
        if (box.Kind is ShapeKind.Line or ShapeKind.RisingLine)
        {
            var length = new Length(Math.Sqrt(box.Width * box.Width + box.Height * box.Height));
            // A number only, at the line's middle, moved to a side the line does not cross:
            // above a flat line, right of an upright one, up and away from a slanted one.
            (int, int) beside = box.Height == 0 ? (0, -1)
                : box.Width == 0 ? (1, 0)
                : box.Kind == ShapeKind.RisingLine ? (-1, -1) : (1, -1);
            size.Add(new Dimension(Measure.Length, 0, true, middleX, middleX, middleY, 0, length, true, beside));
            if (box.Width > 0 && box.Height > 0)
                size.Add(new(Measure.Angle,0,true,middleX,middleX,middleY,0,
                    new(Math.Atan2(box.Height,box.Width)*180/Math.PI),false,beside));
        }
        else if (box.Kind == ShapeKind.Oval && Math.Abs(box.Width - box.Height) < RoundTolerance)
        {
            size.Add(new Dimension(Measure.Diameter, 0, true, box.Left, right, bottom, 1, new(box.Width), true));
        }
        else
        {
            size.Add(new Dimension(Measure.Width, 0, true, box.Left, right, bottom, 1, new(box.Width), resizable));
            size.Add(new Dimension(Measure.Height, 0, false, box.Top, bottom, right, 1, new(box.Height), resizable));
        }

        size.Add(new Dimension(Measure.Left, 0, true, Math.Min(0, box.Left), Math.Max(0, box.Left), middleY, 0, new(box.Left), true));
        size.Add(new Dimension(Measure.Top, 0, false, Math.Min(0, box.Top), Math.Max(0, box.Top), middleX, 0, new(box.Top), true));
        return size.ToArray();
    }
}
