namespace SlideCAD.Documents;

// Keep only one document aggregate and one slide. The caller publishes the snapshot
// only if the original list is still open when the background read completes.
public sealed record SavedSnapshot(string Path, DateTime Modified, int SlideId, SavedValues Values)
{
    public static SavedSnapshot? Load(string path, int id, CancellationToken cancel, SavedSnapshot? previous = null)
    {
        if (cancel.IsCancellationRequested) return null;
        var modified = File.GetLastWriteTimeUtc(path);
        if (previous?.Path != path || previous.Modified != modified) previous = null;
        if (previous?.SlideId == id) return previous;
        var values = DocumentUsage.ReadSaved(path, id, cancel, previous?.Values.Document);
        if (values == null || cancel.IsCancellationRequested || File.GetLastWriteTimeUtc(path) != modified) return null;
        return new(path, modified, id, values);
    }
}
