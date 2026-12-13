using Microsoft.Office.Core;
using SlideCAD.Core;
using System.Diagnostics;
using P = Microsoft.Office.Interop.PowerPoint;

namespace SlideCAD.PowerPoint;

public sealed partial class PowerPointLink
{
    // NFR-09: reuse the presentation from the v1 PageSetup read. Path + FullName, at most 2.
    public Task<string?> ReadDocumentPath(long id) => worker.InvokeAsync<string?>(() =>
    {
        if (!Current(id) || presentation == null) return null;
        try
        {
            string folder = presentation.Path;
            if (string.IsNullOrEmpty(folder)) return null;
            string path = presentation.FullName;
            Metrics.Log("DocumentPath", 2);
            return path;
        }
        catch (Exception e) { Metrics.Log("PathError", code: e.HResult); return null; }
    }).Task;

    const MsoTriState Yes = MsoTriState.msoTrue;
    static Rgb? Color(int bgr) => bgr < 0 ? null : new((byte)bgr, (byte)(bgr >> 8), (byte)(bgr >> 16));
    static int Bgr(Rgb c) => c.R | (c.G << 8) | (c.B << 16);
    bool Current(long id) => enabled && !dragging && last is { Visible: true } s && s.Stamp == id && stamp == id && !refreshQueued;

    // Aggregate ShapeRange properties report mixed values. Text 8–10, fill 5, line 4, capped at 15 combined. Stop issuing calls before the deadline.
    public Task<FormatNow> ReadFormat(long id) => worker.InvokeAsync(() =>
    {
        if (!Current(id) || selectedRange is not { } r) return new FormatNow();
        var tools = Tools.For(last!.Facts);
        int calls = 0;
        var clock = Stopwatch.StartNew();
        Rgb? fill = null, line = null, text = null;
        string? name = null;
        double? size = null;
        T ReadValue<T>(Func<T> get)
        {
            if (calls >= 15 || clock.Elapsed.TotalMilliseconds >= 16) throw new TimeoutException();
            calls++;
            return get();
        }
        try
        {
            MessageFilter.InteractiveRead = true;
            if (tools.Contains(ToolKind.Font) && last.Selection.Length == 1)
            {
                var tr = selectedText;
                if (tr == null)
                {
                    var frame = ReadValue(() => r.TextFrame);
                    tr = ReadValue(() => frame.TextRange);
                }
                var runs = ReadValue(() => tr.Runs());
                if (ReadValue(() => runs.Count) == 1)
                {
                    var font = ReadValue(() => tr.Font);
                    float points = ReadValue(() => font.Size);
                    if (points > 0) size = points;
                    bool east = FontQuery.Korean(ReadValue(() => tr.Text));
                    name = east ? ReadValue(() => font.NameFarEast) : ReadValue(() => font.Name);
                    var color = ReadValue(() => font.Color);
                    text = Color(ReadValue(() => color.RGB));
                }
            }
            if (tools.Contains(ToolKind.Fill))
            {
                var f = ReadValue(() => r.Fill);
                if (ReadValue(() => f.Visible) == Yes && ReadValue(() => f.Type) == MsoFillType.msoFillSolid)
                {
                    var c = ReadValue(() => f.ForeColor);
                    fill = Color(ReadValue(() => c.RGB));
                }
            }
            if (tools.Contains(ToolKind.Outline) || tools.Contains(ToolKind.LineColor))
            {
                var l = ReadValue(() => r.Line);
                if (ReadValue(() => l.Visible) == Yes) { var c = ReadValue(() => l.ForeColor); line = Color(ReadValue(() => c.RGB)); }
            }
        }
        catch (TimeoutException) { }
        catch (Exception e) { Metrics.Log("FormatError", code: e.HResult); }
        finally { MessageFilter.InteractiveRead = false; }
        Metrics.Log("FormatRead", calls, clock.Elapsed.TotalMilliseconds);
        return new FormatNow(text, fill, line, name, size);
    }).Task;
}
