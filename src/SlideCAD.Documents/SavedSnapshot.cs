using SlideCAD.Core;

namespace SlideCAD.Documents;

// One saved file: its document aggregate and every slide read so far (all of them after a
// Python read). Moving to another slide of the same saved file needs no new read. The caller
// publishes the snapshot only if the original list is still open when the read completes.
public sealed record SavedSnapshot(string Path, DateTime Modified, int SlideId, SavedValues Values, long Size = 0,
    IReadOnlyDictionary<int, Usage>? Known = null)
{
    public bool Knows(string path, int id) => Path == path && (SlideId == id && Values.Slide != null || Known?.ContainsKey(id) == true);

    public static SavedSnapshot? Load(string path, int id, CancellationToken cancel, SavedSnapshot? previous = null, Func<SavedValues?>? fallback = null)
    {
        if (cancel.IsCancellationRequested) return null;
        var file = new FileInfo(path);
        var modified = file.LastWriteTimeUtc;
        if (!file.Exists) return fallback?.Invoke() is { } read ? With(new(path, modified, id, read), read) : null;
        long size = file.Length;
        if (previous?.Path != path || previous.Modified != modified || previous.Size != size) previous = null;
        if (previous?.SlideId == id) return previous;
        if (previous?.Known?.TryGetValue(id, out var known) == true)
            return previous with { SlideId = id, Values = new(previous.Values.Document, known) };
        var values = DocumentUsage.ReadSaved(path, id, cancel, out var failure, previous?.Values.Document);
        if (failure is ReadFailure.NotZip or ReadFailure.Io && !cancel.IsCancellationRequested)
            values = fallback?.Invoke();
        file.Refresh();
        if (values == null || cancel.IsCancellationRequested || file.LastWriteTimeUtc != modified || file.Length != size) return null;
        return With(new(path, modified, id, values, size, previous?.Known), values);
    }

    static SavedSnapshot With(SavedSnapshot next, SavedValues values)
    {
        var known = new Dictionary<int, Usage>(next.Known ?? new Dictionary<int, Usage>());
        foreach (var (key, usage) in values.Slides ?? new Dictionary<int, Usage>()) known[key] = usage;
        if (values.Slide != null) known[next.SlideId] = values.Slide;
        return next with { Known = known, Values = values with { Slides = null } };
    }
}
