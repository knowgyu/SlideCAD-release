using SlideCAD.Core;
using P = Microsoft.Office.Interop.PowerPoint;

namespace SlideCAD.PowerPoint;

public enum ApplyResult { Applied, SelectionChanged, Rejected, Failed }

// Changes planned against the scene with this Stamp.
public record ApplyRequest(long Stamp, ShapeChange[] Changes, FormatChange? Format = null);

public sealed partial class PowerPointLink
{
    public Task<ApplyResult> Apply(ApplyRequest request) => worker.InvokeAsync(() => Write(request)).Task;

    // FR-24, FR-25, FR-26, FR-28, FR-30: write only after confirming the selection still matches
    // the request, as one PowerPoint undo entry. If a write fails halfway, undo what was written.
    ApplyResult Write(ApplyRequest request)
    {
        if (app == null || !enabled) return ApplyResult.SelectionChanged;
        bool wroteAny = false;
        nint powerPointWindow = 0;
        int slideAtStart = 0;
        try
        {
            var before = Read();
            if (!before.Visible || request.Stamp != before.Stamp || last?.Stamp != before.Stamp) return ApplyResult.SelectionChanged;
            powerPointWindow = before.PowerPointWindow;
            slideAtStart = slideId;

            var wanted = request.Changes.ToDictionary(c => c.Key);
            if (wanted.Count == 0 && request.Format == null) return ApplyResult.Applied;
            bool swap = before.Selection.Length == 2 && request.Changes.SequenceEqual(Swap.Plan(before.Selection[0], before.Selection[1]));
            if (request.Format == null && !swap && !Edits.Check(before.Selection, request.Changes)) return ApplyResult.Rejected;

            // 2 for window + selection, 2 for child check + range.
            var selection = app.ActiveWindow.Selection;
            var range = selection.HasChildShapeRange ? selection.ChildShapeRange : selection.ShapeRange;
            var targets = new List<(P.Shape Shape, ShapeChange Change)>();
            // No shape lookup for format-only requests. Otherwise 1 + 2 per shape.
            int count = wanted.Count == 0 ? 0 : range.Count;
            for (int i = 1; i <= count; i++)
            {
                var shape = range[i];
                if (wanted.TryGetValue(shape.Id, out var change)) targets.Add((shape, change));
            }

            var verified = Read();
            if (!verified.Visible || targets.Count != wanted.Count || verified.Stamp != request.Stamp) return ApplyResult.SelectionChanged;

            // ADR 0003: one entry, so a single Ctrl+Z in PowerPoint reverts the whole edit.
            if (request.Format is { } format)
            {
                if (wanted.Count != 0 || !Allowed(verified.Facts, format)) return ApplyResult.Rejected;
                app.StartNewUndoEntry(); // 1
                WriteFormat(range, selection, verified.Facts, format, () => wroteAny = true);
                return ApplyResult.Applied;
            }
            app.StartNewUndoEntry();
            foreach (var (shape, change) in targets)
            {
                // Swap writes only the two coordinates (2 calls per shape).
                if (swap)
                {
                    shape.Left = (float)change.Left!.Value;
                    wroteAny = true;
                    shape.Top = (float)change.Top!.Value;
                }
                else Write(shape, change);
                wroteAny = true;
            }
            return ApplyResult.Applied;
        }
        catch (Exception ex)
        {
            Metrics.Log("ApplyFailed", code: ex.HResult);
            if (!wroteAny) return ApplyResult.Rejected;
            RollBack(powerPointWindow, slideAtStart);
            return ApplyResult.Failed;
        }
        finally
        {
            QueueRefresh();
        }
    }

    // Sizes keep the top-left corner, as in PowerPoint's Size box (FR-28). PowerPoint already keeps
    // it when Width or Height is set; it is put back only if a shape moved anyway.
    static void Write(P.Shape shape, ShapeChange change)
    {
        float left = shape.Left;
        float top = shape.Top;
        if (change.Width is { } width) shape.Width = (float)width;
        if (change.Height is { } height) shape.Height = (float)height;
        if (change.Left is { } newLeft) shape.Left = (float)newLeft;
        else if (shape.Left != left) shape.Left = left;
        if (change.Top is { } newTop) shape.Top = (float)newTop;
        else if (shape.Top != top) shape.Top = top;
    }

    // Undo only while PowerPoint still shows the window and slide we wrote to.
    void RollBack(nint powerPointWindow, int slide)
    {
        try
        {
            if (app!.HWND == powerPointWindow && ((P.Slide)app.ActiveWindow.View.Slide).SlideID == slide)
                app.CommandBars.ExecuteMso("Undo");
        }
        catch (Exception undo)
        {
            Metrics.Log("RollbackFailed", code: undo.HResult);
        }
    }
}
