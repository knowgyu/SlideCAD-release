using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using SlideCAD.Core;
using SlideCAD.Overlay;
using SlideCAD.PowerPoint;

namespace SlideCAD;

// Wires the PowerPoint link to the overlay: scenes flow in, edits flow back out.
sealed partial class App : Application
{
    const uint LOCALE_IMEASURE = 13;

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern int GetLocaleInfoEx(string? locale, uint type, StringBuilder result, int length);

    readonly Toolbar toolbar = new();
    readonly DimensionOverlay overlay = new();
    readonly PowerPointLink link = new();
    Scene? latest;

    [STAThread]
    public static void Main()
    {
        // FR-44: one SlideCAD per user session; a second launch just exits.
        using var instance = new Mutex(true, @"Local\SlideCAD.v1", out bool first);
        if (!first && !Host.TakeOver(instance)) return;

        // NFR-11: an error ends SlideCAD only, after a log line.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Metrics.Log("Fatal", code: (e.ExceptionObject as Exception)?.HResult ?? 0);

        // Avoid per-monitor GPU staging buffers for the transparent overlay windows.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.toolbar.Expanded += app.Preview;
        app.toolbar.Apply += app.ApplyFormat;
        app.toolbar.Click += app.Tool;
        app.toolbar.Equalize += app.Equalize;
        app.overlay.Commit += app.ApplyEdit;
        app.link.SceneChanged += app.RenderScene;
        app.Tray();
        using var host = new Host(
            () => app.tray?.ShowBalloonTip(5000, "SlideCAD", "SlideCAD가 이미 실행 중입니다", System.Windows.Forms.ToolTipIcon.None),
            () => { app.overlay.Hide(); app.Shutdown(); });
        app.link.Start();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Metrics.Log("Unhandled", code: e.Exception.HResult);
            e.Handled = true;
            app.Shutdown(1);
        };
        app.Run();
    }

    async void Equalize(long stamp, bool column, Length? value)
    {
        if (latest is not { Visible:true, Facts.Table: { } grid, Facts.TableRange: { Merged:false } range } scene ||
            scene.Stamp != stamp) return;
        var plan = TableEdit.Plan(grid,column,range,value);
        if (plan.Length == 0) { toolbar.Result(stamp,true,false); return; }
        var result = await link.Apply(stamp,plan);
        toolbar.Result(stamp,result.Result == ApplyResult.Applied,result.Result == ApplyResult.SelectionChanged);
    }

    async void Tool(long stamp, ToolKind kind)
    {
        if (latest is not { Visible: true } scene || stamp != scene.Stamp) return;
        if (kind != ToolKind.Swap) { OpenList(scene, kind); return; }
        if (scene.Selection.Length != 2) return;
        var result = await link.Apply(new(stamp, Swap.Plan(scene.Selection[0], scene.Selection[1])));
        toolbar.Result(stamp, result == ApplyResult.Applied, result == ApplyResult.SelectionChanged);
    }

    async void ApplyEdit(OverlayModel request, int index, Length value, bool all)
    {
        if (request.Dimensions[index].Measure is Measure.ColumnWidth or Measure.RowHeight)
        {
            if (latest?.Stamp != request.Stamp || latest.Facts.Table is not { } grid)
            {
                overlay.Result(request,false,true);
                return;
            }
            var dimension = request.Dimensions[index];
            var plan = TableEdit.Plan(grid,dimension.Measure == Measure.ColumnWidth,dimension.Index,value);
            if (plan.Length == 0)
            {
                overlay.Result(request,value.Pt > 0,false);
                return;
            }
            var table = await link.Apply(request.Stamp,plan);
            if (table.Clamped is double actual) overlay.Clamped(request,new(actual));
            else overlay.Result(request,table.Result == ApplyResult.Applied,table.Result == ApplyResult.SelectionChanged);
            return;
        }
        var changes = Edits.Plan(request.Selection, request.Dimensions[index], value, request.Units, all);
        var result = await link.Apply(new ApplyRequest(request.Stamp, changes));
        overlay.Result(request, result == ApplyResult.Applied, result == ApplyResult.SelectionChanged, changes);
    }

    void RenderScene(Scene scene)
    {
        if (!on) return;
        if (scene.State is LinkState.Waiting or LinkState.Off)
        {
            slides.Clear();
            documentCache = null;
            prefetched = default;
        }
        latest = scene;
        toolbar.Hide();
        var units = MeasureUnits();
        var dimensions = scene.Facts.Table?.Dimensions(scene.Facts.TableRange) ?? Dimensions.For(scene.Selection, units);
        // A busy PowerPoint must not close an open input box.
        if (scene.State == LinkState.Busy && overlay.Editing) return;
        if (!scene.Visible)
        {
            overlay.Hide();
            return;
        }

        var pane = scene.Pane;
        var slide = scene.Transform;
        var model = new OverlayModel(
            scene.PowerPointWindow,
            pane.Left, pane.Top, pane.Right - pane.Left, pane.Bottom - pane.Top,
            slide.X, slide.Y, slide.ScaleX, slide.ScaleY,
            scene.Selection, dimensions, units, scene.Stamp);
        SchedulePrefetch(scene);
        toolbar.Show(model, scene.Facts, []);
        if (dimensions.Length == 0) overlay.Hide(); else overlay.Show(model with { Handle = toolbar.Bounds });
        Metrics.Log("Draw", scene.Selection.Length, Stopwatch.GetElapsedTime(scene.Started).TotalMilliseconds);
    }

    // ADR 0001: PowerPoint shows cm or inches from the Windows measurement setting, so we do too.
    static MeasureSystem MeasureUnits()
    {
        var value = new StringBuilder(4);
        GetLocaleInfoEx(null, LOCALE_IMEASURE, value, value.Capacity);
        return value.ToString() == "1" ? MeasureSystem.US : MeasureSystem.Metric;
    }
}
