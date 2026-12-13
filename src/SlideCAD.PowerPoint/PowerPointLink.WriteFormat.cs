using Microsoft.Office.Core;
using P = Microsoft.Office.Interop.PowerPoint;
using SlideCAD.Core;
namespace SlideCAD.PowerPoint;

public sealed partial class PowerPointLink
{
    static bool Allowed(SelectionFacts facts, FormatChange change)
    {
        var tools = Tools.For(facts);
        return change switch
        {
            FontChange(var name, _) => tools.Contains(ToolKind.Font) && !string.IsNullOrWhiteSpace(name),
            SizeChange(var points, var step) => tools.Contains(ToolKind.Size) &&
                (step == 0 ? points is >= 1 and <= 4000 : points == null && step is -1 or 1),
            ColorChange(ColorTarget.Text, not null) => tools.Contains(ToolKind.TextColor),
            ColorChange(ColorTarget.Fill, _) => tools.Contains(ToolKind.Fill),
            ColorChange(ColorTarget.Line, _) => tools.Contains(ToolKind.LineColor) || tools.Contains(ToolKind.Outline),
            _ => false
        };
    }

    // 1 count, 1 index per shape. Write only after both stamp checks.
    void WriteFormat(P.ShapeRange range, P.Selection selection, SelectionFacts facts, FormatChange change, Action wrote)
    {
        if (change is SizeChange(null, var step))
        {
            // 2 calls. PowerPoint handles each mixed-size run independently.
            app!.CommandBars.ExecuteMso(step > 0 ? "FontSizeIncrease" : "FontSizeDecrease");
            wrote();
            return;
        }
        if (facts.Span is { } span)
        {
            var selected = selection.TextRange; // 3 including Start and Length
            if (selected.Start != span.Start || selected.Length != span.Length) throw new InvalidOperationException();
            WriteText(selected, change, wrote);
            return;
        }
        int n = range.Count;
        for (int i = 1; i <= n; i++)
        {
            var shape = range[i];
            switch (change)
            {
                case ColorChange(ColorTarget.Fill, var fill):
                    // Fill, transparency, visible, solid, forecolor/RGB, transparency: 7 max.
                    var f = shape.Fill;
                    if (fill == null) { f.Visible = MsoTriState.msoFalse; wrote(); break; }
                    float opacity = f.Transparency;
                    f.Visible = Yes;
                    wrote();
                    f.Solid();
                    f.ForeColor.RGB = Bgr(fill.Value);
                    f.Transparency = opacity;
                    break;
                case ColorChange(ColorTarget.Line, var line):
                    // Line, visible, forecolor/RGB: 4 max.
                    var l = shape.Line;
                    l.Visible = line == null ? MsoTriState.msoFalse : Yes;
                    wrote();
                    if (line != null) l.ForeColor.RGB = Bgr(line.Value);
                    break;
                default:
                    var text = shape.TextFrame.TextRange; // 2
                    WriteText(text, change, wrote);
                    break;
            }
        }
    }
    static void WriteText(P.TextRange text, FormatChange change, Action wrote)
    {
        var font = text.Font; // 1
        if (change is FontChange(var name, var east))
        {
            font.Name = name; wrote(); // 1
            if (east) font.NameFarEast = name; // 1
        }
        else if (change is SizeChange({ } points, _)) font.Size = (float)points; // 1
        else if (change is ColorChange { Color: { } rgb }) font.Color.RGB = Bgr(rgb); // 2
        else throw new ArgumentException(nameof(change));
        wrote();
    }
}
