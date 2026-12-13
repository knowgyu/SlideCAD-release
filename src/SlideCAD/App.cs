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
        if (!first) return;

        // NFR-11: an error ends SlideCAD only, after a log line.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Metrics.Log("Fatal", code: (e.ExceptionObject as Exception)?.HResult ?? 0);

        // Avoid per-monitor GPU staging buffers for the transparent overlay windows.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.toolbar.Expanded += app.Preview;
        app.toolbar.Apply += app.ApplyFormat;
        app.toolbar.Click += app.Tool;
        app.overlay.Commit += app.ApplyEdit;
        app.link.SceneChanged += app.RenderScene;
        app.Tray();
        app.link.Start();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Metrics.Log("Unhandled", code: e.Exception.HResult);
            e.Handled = true;
            app.Shutdown(1);
        };
        app.Run();
    }

    async void Tool(long stamp, ToolKind kind)
    {
        if (latest is not { Visible: true } scene || stamp != scene.Stamp) return;
        if (kind != ToolKind.Swap) { OpenList(scene, kind); return; }
        if (scene.Selection.Length != 2) return;
        var result = await link.Apply(new(stamp, Swap.Plan(scene.Selection[0], scene.Selection[1])));
        toolbar.Result(stamp, result == ApplyResult.Applied, result == ApplyResult.SelectionChanged);
    }

    async void ApplyEdit(OverlayModel request, int index, Length value)
    {
        var changes = Edits.Plan(request.Selection, request.Dimensions[index], value, request.Units);
        var result = await link.Apply(new ApplyRequest(request.Stamp, changes));
        overlay.Result(request, result == ApplyResult.Applied, result == ApplyResult.SelectionChanged);
    }

    void RenderScene(Scene scene)
    {
        if (!on) return;
        if (scene.State is LinkState.Waiting or LinkState.Off)
        {
            slides.Clear();
            documentCache = null;
        }
        latest = scene;
        toolbar.Hide();
        var dimensions = Dimensions.For(scene.Selection);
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
            scene.Selection, dimensions, MeasureUnits(), scene.Stamp);
        if (dimensions.Length == 0) overlay.Hide(); else overlay.Show(model);
        toolbar.Show(model, scene.Facts, overlay.Labels);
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
