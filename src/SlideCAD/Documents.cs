using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SlideCAD.Documents;
using SlideCAD.PowerPoint;

namespace SlideCAD;
sealed partial class App
{
    SavedSnapshot? documentCache;
    readonly ReadGate reads = new();

    async Task<(SavedValues? Values, string Notice)> GetDocument(Scene scene, CancellationToken cancel)
    {
        try { return await reads.Run(() => ReadSaved(scene, cancel), cancel); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return (null, ""); }
    }

    async Task<(SavedValues? Values, string Notice)> ReadSaved(Scene scene, CancellationToken cancel)
    {
        // Path + FullName only (at most two calls shared by both sections).
        var path = await link.ReadDocumentPath(scene.Stamp);
        if (path == null) return (null, "저장하면 슬라이드와 문서 목록이 보입니다");
        const string unavailable = "저장된 파일에서 목록을 읽을 수 없습니다";
        if (cancel.IsCancellationRequested || path.Length < 3 || path[1] != ':' || path[2] != '\\')
            return (null, unavailable);

        int id = scene.SlideId;
        var previous = documentCache;
        var result = await Task.Factory.StartNew<SavedSnapshot?>(() =>
        {
            var clock = Stopwatch.StartNew();
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                if (cancel.IsCancellationRequested || new DriveInfo(path[..3]).DriveType == DriveType.Network)
                    return null;
                var next = SavedSnapshot.Load(path, id, cancel, previous);
                if (next != null && ReferenceEquals(next, previous)) return previous;
                bool reuse = next != null && ReferenceEquals(next.Values.Document, previous?.Values.Document);
                Metrics.Log(reuse ? "SlideRead" : "DocRead", 0, clock.Elapsed.TotalMilliseconds, next == null ? 1 : 0);
                return next;
            }
            catch (Exception e) { Metrics.Log("DocError", code: e.HResult); return null; }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        if (cancel.IsCancellationRequested || result == null) return (null, unavailable);
        documentCache = result;
        foreach (var key in slides.Keys)
            if (key.Window == scene.PowerPointWindow && slides[key].Updated <= result.Modified)
                slides.Remove(key);
        return (result.Values, "");
    }
}
