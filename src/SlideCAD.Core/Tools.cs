namespace SlideCAD.Core;

public enum SelectionMode { None, Shapes, TextPart }
public enum ToolKind { Swap, Font, Size, TextColor, Fill, Outline, LineColor, EqualWidth, EqualHeight }
public record ShapeFact(ShapeBox Box, bool HasText = false, bool IsPicture = false);
public record TextSpan(int Start, int Length, double Left, double Top, double Width, double Height);
public record SelectionFacts(SelectionMode Mode, ShapeFact[] Shapes, TextSpan? Span = null, ShapeBox? TableBox = null,
    TableGrid? Table = null, TableRange? TableRange = null);

public static class Tools
{
    public static ToolKind[] For(SelectionFacts facts)
    {
        var shapes = facts.Shapes;
        if (facts.Mode == SelectionMode.None || shapes.Length is < 1 or > 20) return [];
        ToolKind[] text = [ToolKind.Font, ToolKind.Size, ToolKind.TextColor];
        if (facts.Table != null && facts.TableRange is { Merged:false } range)
        {
            List<ToolKind> tools = facts.Mode == SelectionMode.TextPart ? [..text] : [];
            if (range.LastColumn > range.Column) tools.Add(ToolKind.EqualWidth);
            if (range.LastRow > range.Row) tools.Add(ToolKind.EqualHeight);
            return tools.ToArray();
        }
        if (facts.Mode == SelectionMode.TextPart) return text;
        List<ToolKind> result = [];
        if (shapes.Length == 2 && shapes.All(s => s.Box.Rotation == 0)) result.Add(ToolKind.Swap);
        if (shapes.Any(s => s.IsPicture || s.Box.Kind == ShapeKind.Frame)) return result.ToArray();
        bool Line(ShapeFact s) => s.Box.Kind is ShapeKind.Line or ShapeKind.RisingLine;
        if (!shapes.Any(Line))
        {
            if (shapes.All(s => s.HasText)) result.AddRange(text);
            result.Add(ToolKind.Fill);
        }
        result.Add(shapes.All(Line) ? ToolKind.LineColor : ToolKind.Outline);
        return result.ToArray();
    }
}
