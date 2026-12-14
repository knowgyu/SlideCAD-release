namespace SlideCAD.Core;

// Only the last 256 applications per category on this slide. Saved document counts stay exact.
public sealed class PendingUsage
{
    public Usage Values { get; } = new();
    readonly Queue<(ColorTarget, Rgb)> colors = new();
    readonly Queue<string> fonts = new();
    readonly Queue<double> sizes = new();

    public Usage Combine(Usage? saved) => Combine([this], saved);

    // The document list: edits on every slide of the document since its last save.
    public static Usage Combine(IEnumerable<PendingUsage> edits, Usage? saved)
    {
        var pending = new Usage();
        foreach (var edit in edits) pending.Merge(edit.Values);
        var result = new Usage { Pending = pending };
        if (saved != null) result.Merge(saved);
        result.Merge(pending);
        return result;
    }

    public bool Remember(FormatChange change)
    {
        switch (change)
        {
            case ColorChange(var target, { } color):
                Record(colors, Values.Colors, (target, color));
                break;
            case FontChange(var name, _) when name.Length is > 0 and <= 128:
                Record(fonts, Values.Fonts, name);
                break;
            case SizeChange({ } size, _) when size is >= 1 and <= 4000:
                Record(sizes, Values.Sizes, size);
                break;
            default:
                return false;
        }
        return true;
    }

    static void Record<T>(Queue<T> history, Dictionary<T, int> counts, T key) where T : notnull
    {
        if (history.Count == 256)
        {
            var oldest = history.Dequeue();
            if (--counts[oldest] == 0) counts.Remove(oldest);
        }
        history.Enqueue(key);
        counts[key] = counts.GetValueOrDefault(key) + 1;
    }
}
