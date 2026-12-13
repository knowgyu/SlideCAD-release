using System.Diagnostics;
using System.Runtime.InteropServices;
using SlideCAD.Core;
using P = Microsoft.Office.Interop.PowerPoint;

namespace SlideCAD.PowerPoint;

public sealed partial class PowerPointLink
{
    TableGrid? cachedGrid;
    P.Table? cachedTable;
    bool tableRetry;

    // Table once on entry. Existing BoundLeft/Top are reused, except for an empty caret (+2).
    SelectionFacts ReadTable(SelectionFacts facts, P.TextRange? text, int slide, nint hwnd)
    {
        if (facts.TableBox is not { Rotation: 0 } box)
        {
            cachedTable = null;
            cachedGrid = null;
            return facts;
        }
        try
        {
            // A height-only change (including Undo) leaves column widths intact.
            if (cachedGrid != null && cachedTable != null && last?.Facts.TableBox is { } prior &&
                prior.Height != box.Height && prior with { Height = box.Height } == box &&
                last.SlideId == slide && last.PowerPointWindow == hwnd)
                cachedGrid = ReadGrid(cachedTable,box,cachedGrid.Widths);
            else if (last?.Facts.TableBox != box || last.SlideId != slide || last.PowerPointWindow != hwnd ||
                cachedTable == null || cachedGrid == null)
            {
                cachedTable = cachedShapes[0].Table;
                cachedGrid = ReadGrid(cachedTable,box);
            }
            if (cachedGrid == null) return facts;
            if (text == null)
            {
                tableRetry = false;
                return facts with { Table = cachedGrid };
            }
            double x = facts.Span is { } s ? s.Left-box.Left : text.BoundLeft;
            double y = facts.Span is { } t ? t.Top-box.Top : text.BoundTop;
            if (x == 0 && y == 0) return facts;
            for (int attempt=0; attempt<2; attempt++)
            {
                if (cachedGrid.CellAt(x,y) is { } cell && CheckCell(cachedTable,cachedGrid,cell) is { } verified)
                {
                    if (!verified.Merged && facts.Span is { } span &&
                        cachedGrid.RangeAt(x,y,span.Width,span.Height) is { } range)
                    {
                        // First Selected was already checked. Confirm the opposite corner only.
                        var end = new TableRange(range.LastRow,range.LastColumn,range.LastRow,range.LastColumn);
                        if (CheckCell(cachedTable,cachedGrid,end) != end) return facts;
                        verified = range;
                    }
                    tableRetry = false;
                    return facts with { Table = cachedGrid, TableRange = verified };
                }
                if (attempt == 0)
                {
                    // Widths too: dragging an inner border trades width between columns
                    // without changing the table box, so the cached widths can be stale.
                    cachedGrid = ReadGrid(cachedTable,box);
                    if (cachedGrid == null) break;
                }
            }
        }
        catch (Exception e) when (e is COMException or NotImplementedException or ArgumentException)
        {
            cachedGrid = null;
            Metrics.Log("TableUnavailable",code:e.HResult);
            // Right after AddTable, Undo or a paste PowerPoint can refuse once (E_FAIL). No new
            // selection event may follow, so read once more shortly after. Once per success.
            if (!tableRetry)
            {
                tableRetry = true;
                _ = Task.Delay(200).ContinueWith(_ => worker.InvokeAsync(QueueRefresh), TaskScheduler.Default);
            }
        }
        return facts;
    }

    // Count + values: m+n+2. Including Table, collections and indexers: 5+2*(m+n).
    // Height-only change reuses the table and widths: 2+2*m. Never enumerate cells.
    static TableGrid? ReadGrid(P.Table table, ShapeBox box, double[]? widths = null)
    {
        var clock = Stopwatch.StartNew();
        var rows = table.Rows;
        var columns = widths == null ? table.Columns : null;
        int m = rows.Count, n = widths?.Length ?? columns!.Count;
        int count = widths == null ? 2 : 1;
        int calls = widths == null ? 5 : 2;
        try
        {
            if (m < 1 || n < 1 || m+n > 60) return null;
            if (widths == null)
            {
                widths = new double[n];
                for (int i=0; i<n; i++)
                {
                    widths[i] = columns![i+1].Width;
                    count++;
                    calls += 2;
                }
            }
            var heights = new double[m];
            for (int i=0; i<m; i++)
            {
                heights[i] = rows[i+1].Height;
                count++;
                calls += 2;
            }
            return new(box.Left,box.Top,widths,heights);
        }
        finally { Metrics.Log("TableRead",count,clock.Elapsed.TotalMilliseconds,calls); }
    }

    // Cell + Selected + Shape + Width + Height. Only a possible merge adds Left and Top.
    static TableRange? CheckCell(P.Table table, TableGrid grid, TableRange hit)
    {
        var clock = Stopwatch.StartNew();
        int calls = 2;
        try
        {
            var cell = table.Cell(hit.Row+1,hit.Column+1);
            if (!cell.Selected) return null;
            var shape = cell.Shape;
            double width = shape.Width, height = shape.Height;
            calls = 5;
            if (Math.Abs(grid.Widths[hit.Column]-width) <= .01 && Math.Abs(grid.Heights[hit.Row]-height) <= .01)
                return hit;
            calls += 2;
            var span = grid.Resolve(shape.Left-grid.Left,shape.Top-grid.Top,width,height);
            return span is { Merged:true } && hit.Row >= span.Row && hit.Row <= span.LastRow &&
                hit.Column >= span.Column && hit.Column <= span.LastColumn ? span : null;
        }
        finally { Metrics.Log("TableCheck",calls == 2 ? 1 : calls-2,clock.Elapsed.TotalMilliseconds,calls); }
    }

    public Task<TableResult> Apply(long expectedStamp, TableChange[] changes) =>
        worker.InvokeAsync(() => WriteTable(expectedStamp,changes)).Task;

    // One selection recheck, StartNewUndoEntry, collection, then index + set per change
    // and one readback on the same object. Only a single row edit may reuse column widths.
    TableResult WriteTable(long expectedStamp, TableChange[] changes)
    {
        if (app == null || !enabled || last?.Stamp != expectedStamp) return new(ApplyResult.SelectionChanged);
        var clock = Stopwatch.StartNew();
        int writes = 0;
        var prior = last;
        try
        {
            var scene = Read();
            if (!scene.Visible || scene.Stamp != expectedStamp || scene.Facts.Table is not { } grid ||
                cachedTable is not { } table) return new(ApplyResult.SelectionChanged);
            var range = scene.Facts.TableRange;
            if (range?.Merged == true || changes.Length == 0) return new(ApplyResult.Rejected);
            bool column = changes[0].Column;
            foreach (var c in changes)
            {
                if (column != c.Column || TableEdit.Plan(grid,column,c.Index,new(c.Size)).Length == 0 ||
                    range != null && (column ? c.Index < range.Column || c.Index > range.LastColumn
                                            : c.Index < range.Row || c.Index > range.LastRow))
                    return new(ApplyResult.Rejected);
            }
            var columns = column ? table.Columns : null;
            var rows = column ? null : table.Rows;
            app.StartNewUndoEntry();
            double? clamped = null;
            foreach (var c in changes)
            {
                if (column)
                {
                    var target = columns![c.Index+1];
                    target.Width = (float)c.Size;
                    writes++;
                    if (c == changes[^1]) _ = target.Width;
                }
                else
                {
                    var target = rows![c.Index+1];
                    target.Height = (float)c.Size;
                    writes++;
                    if (c == changes[^1] && target.Height is var actual && actual > c.Size+.01)
                        clamped = actual;
                }
            }
            return new(ApplyResult.Applied,clamped);
        }
        catch (Exception ex)
        {
            Metrics.Log("TableFailed",writes,code:ex.HResult);
            if (writes != 0) RollBack(prior.PowerPointWindow,prior.SlideId);
            return new(ApplyResult.Failed);
        }
        finally
        {
            Metrics.Log("ApplyTable",writes,clock.Elapsed.TotalMilliseconds,writes == 0 ? 0 : 3+2*writes);
            if (changes.Length != 1 || changes[0].Column || writes == 0) cachedGrid = null;
            QueueRefresh();
        }
    }
}

public sealed record TableResult(ApplyResult Result, double? Clamped = null);
