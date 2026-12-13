using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using Microsoft.Office.Core;
using SlideCAD.Core;
using P = Microsoft.Office.Interop.PowerPoint;

namespace SlideCAD.PowerPoint;

public sealed partial class PowerPointLink
{
    const int MaxShapes = 20;

    // Kept from the last full read so a poll can check for changes with few PowerPoint calls.
    P.DocumentWindow? cachedWindow;
    P.Shape[] cachedShapes = [];
    P.ShapeRange? selectedRange;
    P.TextRange? selectedText;
    P.Presentation? presentation;
    int extraCalls;
    float cachedSlideWidth;
    int slideId;

    // FR-01, FR-02, FR-14: what is selected in the active window's normal slide view, and where
    // the slide is on screen. Anything else gives a hidden scene.
    Scene Read(bool polling = false)
    {
        long started = Stopwatch.GetTimestamp();
        if (polling && ReuseIfUnchanged(started) is { } unchanged) return unchanged;

        extraCalls = 0;
        nint hwnd = app!.HWND;
        Scene Hidden() => new(LinkState.Attached, false, hwnd, default, default, [], stamp, started);

        // The start screen and Backstage have no document window; ActiveWindow would throw.
        if (app.Windows.Count == 0) return Hidden();
        var window = app.ActiveWindow;
        if (Native.IsIconic(hwnd) && last?.PowerPointWindow == hwnd) return last with { Visible = false, Started = started };
        if (!InSlideEditing(window) || Native.IsIconic(hwnd)) return Hidden();

        var selection = window.Selection;
        // Text being edited inside a shape counts as that shape being selected (FR-01).
        var selectionType = selection.Type; // v1 1 call, also covers range-only selection events (T0).
        if (selectionType is not (P.PpSelectionType.ppSelectionShapes or P.PpSelectionType.ppSelectionText)) return Hidden();
        // Shapes picked inside a group are measured on their own (FR-02).
        var range = selection.HasChildShapeRange ? selection.ChildShapeRange : selection.ShapeRange;
        int count = range.Count;
        if (count is < 1 or > MaxShapes) return Hidden();

        cachedWindow = window;
        cachedShapes = new P.Shape[count];
        selectedRange = range;
        var facts = new ShapeFact[count];
        // 4+ shapes: ask the range as a whole (1 type, up to 2 text calls).
        var common = count > 3 ? range.Type : default;
        if (count > 3) extraCalls++;
        bool allText = false;
        if (count > 3 && SupportsText(common))
        {
            extraCalls += 2;
            allText = range.TextFrame.HasText == MsoTriState.msoTrue;
        }
        bool table = false;
        var boxes = ImmutableArray.CreateBuilder<ShapeBox>(count);
        for (int i = 0; i < count; i++)
        {
            var shape = cachedShapes[i] = range[i + 1];
            // One shape reuses Type from v1. 2–3 shapes: Type + TextFrame + HasText each.
            var type = count > 3 ? common : shape.Type;
            if (count is 2 or 3) extraCalls++;
            bool text = allText || type == MsoShapeType.msoTextBox;
            if (count <= 3 && !text && SupportsText(type))
            {
                extraCalls += 2;
                text = shape.TextFrame.HasText == MsoTriState.msoTrue;
            }
            var kind = count == 1 ? KindOf(shape, type, out table) : type == MsoShapeType.msoLine ? ShapeKind.Line : ShapeKind.Box;
            boxes.Add(new ShapeBox(shape.Id, shape.Left, shape.Top, shape.Width, shape.Height, shape.Rotation, kind));
            bool unsupported = !SupportsText(type) && type != MsoShapeType.msoLine;
            facts[i] = new(boxes[i] with { Kind = kind }, text, unsupported);
        }
        var selected = boxes.MoveToImmutable();

        var slide = (P.Slide)window.View.Slide; // v1 View + Slide, reuse SlideID below for file lookup.
        int currentSlide = slide.SlideID;
        TextSpan? span = null;
        P.TextRange? cellText = null;
        selectedText = null;
        // Reuse the selected range at expansion. Never materialize TextRange on empty auto-shapes.
        if (count == 1 && selectionType == P.PpSelectionType.ppSelectionText)
        {
            var tr = selection.TextRange;
            if (table) cellText = tr;
            int length = tr.Length; // 2 including Selection.TextRange
            extraCalls += 2;
            if (length > 0)
            {
                selectedText = tr;
                extraCalls += 5; // start + 4 bounds
                span = new(tr.Start, length, tr.BoundLeft, tr.BoundTop, tr.BoundWidth, tr.BoundHeight);
            }
        }
        else if (count == 1 && extraCalls <= 8 && facts.All(f => f.HasText))
        {
            extraCalls += 2;
            selectedText = range.TextFrame.TextRange;
        }
        if (table && span != null)
            span = span with { Left = span.Left + selected[0].Left, Top = span.Top + selected[0].Top };
        var info = new SelectionFacts(span == null ? SelectionMode.Shapes : SelectionMode.TextPart, facts, span, table ? selected[0] : null);
        info = ReadTable(info, cellText, currentSlide, hwnd);
        Metrics.Log("Facts", count, Stopwatch.GetElapsedTime(started).TotalMilliseconds, extraCalls);
        bool changed = last == null || last.Facts.TableRange != info.TableRange || last.Facts.Table != info.Table
            // Formatting can change bounds without changing the selected characters.
            || last.Facts.Span?.Start != span?.Start || last.Facts.Span?.Length != span?.Length
            || !last.Facts.Shapes.SequenceEqual(facts)
            || hwnd != last.PowerPointWindow
            || slideId != currentSlide
            || !selected.SequenceEqual(last.Selection);
        if (changed) stamp++;
        slideId = currentSlide;

        presentation = window.Presentation;
        var setup = presentation.PageSetup;
        float width = cachedSlideWidth = setup.SlideWidth;
        float height = setup.SlideHeight;
        int x = window.PointsToScreenPixelsX(0);
        int y = window.PointsToScreenPixelsY(0);
        var transform = new SlideToScreen(
            x, y,
            (window.PointsToScreenPixelsX(width) - x) / (double)width,
            (window.PointsToScreenPixelsY(height) - y) / (double)height);
        var pane = SlidePane(hwnd);
        return new Scene(LinkState.Attached, pane != default, hwnd, pane, transform, selected, stamp, started) { Facts = info, SlideId = slideId };
    }

    // A poll returns the last scene when the view and every selected shape are where they were.
    Scene? ReuseIfUnchanged(long started)
    {
        if (last is not { Visible: true } old || cachedWindow is not { } window) return null;
        if (old.PowerPointWindow != app!.HWND || !InSlideEditing(window) || Native.IsIconic(old.PowerPointWindow)) return null;

        int x = window.PointsToScreenPixelsX(0);
        int y = window.PointsToScreenPixelsY(0);
        double scale = (window.PointsToScreenPixelsX(cachedSlideWidth) - x) / (double)cachedSlideWidth;
        if (x != old.Transform.X || y != old.Transform.Y || scale != old.Transform.ScaleX) return null;
        if (old.Pane != SlidePane(old.PowerPointWindow)) return null;

        for (int i = 0; i < cachedShapes.Length; i++)
        {
            var shape = cachedShapes[i];
            var box = old.Selection[i];
            bool same = shape.Left == box.Left && shape.Top == box.Top && shape.Width == box.Width
                && shape.Height == box.Height && shape.Rotation == box.Rotation;
            if (!same) return null;
        }
        return old with { Started = started };
    }

    // FR-06: groups, tables, charts and SmartArt are frames; straight lines and connectors are
    // lines; ovals are measured as circles when round. Everything else is a box.
    static bool SupportsText(MsoShapeType t) => t is MsoShapeType.msoAutoShape or MsoShapeType.msoTextBox
        or MsoShapeType.msoFreeform or MsoShapeType.msoPlaceholder or MsoShapeType.msoTextEffect;

    static ShapeKind KindOf(P.Shape shape, MsoShapeType type, out bool table)
    {
        const MsoTriState Yes = MsoTriState.msoTrue;

        // Reuse the existing HasTable query (FR-114, 0 additional calls).
        // AutoShapes, lines and text boxes cannot be tables, charts or SmartArt.
        // Skip three cross-process probes on this common path.
        bool simple = type is MsoShapeType.msoAutoShape or MsoShapeType.msoTextBox or MsoShapeType.msoLine;
        table = !simple && type != MsoShapeType.msoGroup && shape.HasTable == Yes;
        if (type == MsoShapeType.msoGroup || table || !simple && (shape.HasChart == Yes || shape.HasSmartArt == Yes))
            return ShapeKind.Frame;
        if (type == MsoShapeType.msoLine || shape.Connector == Yes)
        {
            // A line's box is its two ends; one flip (not both) makes it run bottom-left to top-right.
            bool rising = (shape.HorizontalFlip == Yes) != (shape.VerticalFlip == Yes);
            return rising ? ShapeKind.RisingLine : ShapeKind.Line;
        }
        if (type == MsoShapeType.msoAutoShape && shape.AutoShapeType == MsoAutoShapeType.msoShapeOval) return ShapeKind.Oval;
        return ShapeKind.Box;
    }

    static bool InSlideEditing(P.DocumentWindow window) =>
        window.ViewType == P.PpViewType.ppViewNormal && window.ActivePane.ViewType == P.PpViewType.ppViewSlide;

    // The slide editing area is PowerPoint's child window of class "mdiClass".
    static ScreenRect SlidePane(nint powerPointWindow)
    {
        nint pane = 0;
        Native.EnumChildWindows(powerPointWindow, (child, _) =>
        {
            var name = new StringBuilder(128);
            Native.GetClassName(child, name, name.Capacity);
            if (name.ToString() != "mdiClass") return true;
            pane = child;
            return false;
        }, 0);
        return Native.GetWindowRect(pane, out var rect) ? rect : default;
    }
}
