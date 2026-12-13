namespace SlideCAD.Documents;

// Keep only one document aggregate and one slide. The caller publishes the snapshot
// only if the original list is still open when the background read completes.
public sealed record SavedSnapshot(string Path, DateTime Modified, int SlideId, SavedValues Values, long Size = 0)
{
    public static SavedSnapshot? Load(string path, int id, CancellationToken cancel, SavedSnapshot? previous = null, Func<SavedValues?>? fallback = null)
    {
        if (cancel.IsCancellationRequested) return null;
        var file = new FileInfo(path);
        var modified = file.LastWriteTimeUtc;
        if (!file.Exists) return fallback?.Invoke() is { } read ? new(path, modified, id, read) : null;
        long size = file.Length;
        if (previous?.Path != path || previous.Modified != modified || previous.Size != size) previous = null;
        if (previous?.SlideId == id) return previous;
        var values = DocumentUsage.ReadSaved(path, id, cancel, out var failure, previous?.Values.Document);
        if (failure is ReadFailure.NotZip or ReadFailure.Io && !cancel.IsCancellationRequested)
            values = fallback?.Invoke();
        file.Refresh();
        if (values == null || cancel.IsCancellationRequested || file.LastWriteTimeUtc != modified || file.Length != size) return null;
        return new(path, modified, id, values, size);
    }
}
