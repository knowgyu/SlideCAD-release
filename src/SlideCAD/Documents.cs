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

    readonly PythonWorker python = new(Metrics.Log);

    // Path + FullName only (at most two calls shared by both sections).
    async Task<(SavedValues? Values, string Notice)> GetDocument(Scene scene, CancellationToken cancel, Action<SavedValues?, string> show)
    {
        var path = await link.ReadDocumentPath(scene.Stamp);
        if (path == null) return (null, "저장하면 슬라이드와 문서 목록이 보입니다");
        const string unavailable = "저장된 파일에서 목록을 읽을 수 없습니다";
        if (cancel.IsCancellationRequested || !ReadGate.Supported(path)) return (null, unavailable);
        int id = scene.SlideId;
        var previous = documentCache;
        show(previous?.Path == path
            ? new SavedValues(previous.Values.Document, previous.SlideId == id ? previous.Values.Slide : null)
            : null, previous?.Path == path ? "" : "읽는 중");
        int code = 0;
        SavedSnapshot? result;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var token = deadline.Token;
        try
        {
            deadline.CancelAfter(10000);
            result = await reads.Run(() => Task.Factory.StartNew(() =>
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                var clock = Stopwatch.StartNew();
                bool network = path.StartsWith(@"\\") || new DriveInfo(path[..3]).DriveType == DriveType.Network;
                if (!network) deadline.CancelAfter(Timeout.Infinite);
                var next = SavedSnapshot.Load(path, id, token, previous, () =>
                {
                    var values = python.Read(path, id, token, network);
                    code = python.Code;
                    return values;
                });
                if (next != null && ReferenceEquals(next, previous)) return previous;
                bool reuse = next != null && ReferenceEquals(next.Values.Document, previous?.Values.Document);
                Metrics.Log(reuse ? "SlideRead" : "DocRead", 0, clock.Elapsed.TotalMilliseconds, next == null ? 1 : 0);
                return next;
            }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default), token).WaitAsync(token);
        }
        catch (OperationCanceledException) { return (null, unavailable); }
        catch (Exception e) { Metrics.Log("DocError", code: e.HResult); return (null, unavailable); }
        if (token.IsCancellationRequested || result == null) return (null, code switch
        {
            1 => "Python 3.8 이상이 있으면 이 문서 목록이 보입니다",
            2 => "Python 3.8 이상이 필요합니다",
            _ => unavailable
        });
        documentCache = result;
        foreach (var key in slides.Keys)
            if (key.Window == scene.PowerPointWindow && slides[key].Updated <= result.Modified)
                slides.Remove(key);
        return (result.Values, "");
    }
}
