using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using SlideCAD.Core;
using P = Microsoft.Office.Interop.PowerPoint;

namespace SlideCAD.PowerPoint;

// The only code that talks to PowerPoint (ADR 0002, 0005). All PowerPoint calls run on one
// dedicated STA thread ("worker"); results reach the UI thread as immutable Scene snapshots.
// SlideCAD only attaches to a running PowerPoint. It never starts or closes it (NFR-10).
public sealed partial class PowerPointLink : IDisposable
{
    static readonly Guid PowerPointClsid = new("91493441-5A91-11CF-8700-00AA0060263B");
    const int RPC_E_CALL_REJECTED = unchecked((int)0x80010001);
    const int RPC_E_SERVERCALL_RETRYLATER = unchecked((int)0x8001010A);

    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly Dispatcher worker;
    readonly DispatcherTimer attachTimer;   // FR-40: look for PowerPoint every 2 s while waiting
    readonly DispatcherTimer pollTimer;     // FR-15, FR-16: re-check geometry while 2+ shapes are selected
    readonly DispatcherTimer mouseTimer;    // FR-17: hide while the left button is held in the slide pane

    P.Application? app;
    bool enabled;
    Scene? last;        // last published scene
    long stamp;
    bool refreshQueued;

    public event Action<Scene>? SceneChanged;

    public PowerPointLink()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            Native.SetThreadDpiAwarenessContext(Native.PerMonitorAwareV2);
            MessageFilter.Register(new MessageFilter());
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
            MessageFilter.Register(null);
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        worker = ready.Task.Result;

        attachTimer = new DispatcherTimer(DispatcherPriority.Background, worker) { Interval = TimeSpan.FromSeconds(2) };
        attachTimer.Tick += (_, _) => Connect();
        pollTimer = new DispatcherTimer(DispatcherPriority.Background, worker) { Interval = TimeSpan.FromMilliseconds(250) };
        pollTimer.Tick += (_, _) => Refresh(polling: true);
        mouseTimer = new DispatcherTimer(DispatcherPriority.Background, worker) { Interval = TimeSpan.FromMilliseconds(33) };
        mouseTimer.Tick += (_, _) => CheckMouse();
    }

    public void Start() => worker.InvokeAsync(() => { enabled = true; Connect(); });

    // FR-50: turning SlideCAD off releases PowerPoint and stops every timer.
    public void Stop() => worker.InvokeAsync(() => { enabled = false; Disconnect(); });

    public void Dispose()
    {
        Stop();
        worker.BeginInvokeShutdown(DispatcherPriority.Background);
    }

    void Connect()
    {
        if (!enabled || app != null) return;
        try
        {
            var clsid = PowerPointClsid;
            Native.GetActiveObject(ref clsid, 0, out object running);
            app = (P.Application)running;
            attachTimer.Stop();
            Subscribe();
        }
        catch (Exception)
        {
            Disconnect();
        }
    }

    // FR-41: drop every PowerPoint reference so PowerPoint can exit (NFR-12), then wait again.
    void Disconnect()
    {
        attachTimer.Stop();
        if (app != null)
        {
            Unsubscribe();
            Marshal.ReleaseComObject(app);
            app = null;
        }
        Clear(enabled ? LinkState.Waiting : LinkState.Off);
        if (enabled) attachTimer.Start();
    }

    void Subscribe()
    {
        app!.WindowSelectionChange += OnSelectionChange;
        app.WindowActivate += OnWindowActivate;
        app.PresentationCloseFinal += OnPresentationClosed;
        Refresh();
    }

    // Every reference that can point into one presentation.
    void Forget()
    {
        cachedTable = null; cachedGrid = null;
        selectedRange = null; selectedText = null; presentation = null;
        cachedWindow = null;
        cachedShapes = [];
        dragging = false;
        mouseTimer.Stop();
        pollTimer.Stop();
    }

    void Unsubscribe()
    {
        Forget();
        try
        {
            app!.WindowSelectionChange -= OnSelectionChange;
            app.WindowActivate -= OnWindowActivate;
            app.PresentationCloseFinal -= OnPresentationClosed;
        }
        catch (COMException)
        {
            // PowerPoint is already gone.
        }
    }

    // PowerPoint raises these on the worker thread while it is in the middle of its own work,
    // so each one only queues a read for later.
    void OnSelectionChange(P.Selection selection) => QueueRefresh();
    void OnWindowActivate(P.Presentation presentation, P.DocumentWindow window) => QueueRefresh();
    // Another document still open: drop what pointed into the closed one and read the window now
    // in front. Only the last one closing lets go of PowerPoint, so it can exit (NFR-12). The
    // closing presentation may or may not still be counted here; two or more means another stays.
    void OnPresentationClosed(P.Presentation presentation) => worker.InvokeAsync(() =>
    {
        int open;
        try { open = app?.Presentations.Count ?? 0; }
        catch (COMException) { open = 0; }
        if (open < 2) { Disconnect(); return; }
        Forget();
        QueueRefresh();
    });

    // Collapses a burst of events into one read and keeps the arrival time for the latency log.
    void QueueRefresh()
    {
        if (refreshQueued) return;
        long received = Stopwatch.GetTimestamp();
        refreshQueued = true;
        worker.InvokeAsync(() =>
        {
            refreshQueued = false;
            Refresh(received: received);
        });
    }

    void Refresh(bool polling = false, long received = 0)
    {
        if (app == null || dragging) return;
        try
        {
            var scene = Read(polling);
            Metrics.Log(polling ? "Poll" : "Event", scene.Selection.Length, Stopwatch.GetElapsedTime(scene.Started).TotalMilliseconds);
            Publish(received == 0 ? scene : scene with { Started = received });
        }
        catch (COMException e) when (e.HResult is RPC_E_CALL_REJECTED or RPC_E_SERVERCALL_RETRYLATER)
        {
            // FR-42: PowerPoint is busy. Hide and keep polling until it answers again.
            Clear(LinkState.Busy);
        }
        catch (Exception e)
        {
            Metrics.Log("Disconnect", code: e.HResult);
            Disconnect();
        }
    }

    void Clear(LinkState state) =>
        Publish(new Scene(state, false, 0, default, default, [], ++stamp, Stopwatch.GetTimestamp()));

    // Sends the scene to the UI thread unless it equals the last one apart from its timestamp.
    void Publish(Scene scene)
    {
        bool measuring = scene.Selection.Length >= 1;
        mouseTimer.IsEnabled = measuring;
        pollTimer.IsEnabled = measuring || scene.State == LinkState.Busy;

        bool unchanged = last != null
            && last with { Started = scene.Started, Selection = scene.Selection, Facts = scene.Facts } == scene
            && last.Facts.Span == scene.Facts.Span
            && last.Selection.SequenceEqual(scene.Selection);
        if (unchanged) return;

        last = scene;
        ui.InvokeAsync(() => SceneChanged?.Invoke(scene));
    }
}
