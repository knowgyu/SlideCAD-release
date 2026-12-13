namespace SlideCAD.Core;

// Only the last 256 applications per category on this slide. Saved document counts stay exact.
public sealed class PendingUsage
{
    public Usage Values { get; } = new();
    readonly Queue<(ColorTarget, Rgb)> colors = new();
    readonly Queue<string> fonts = new();
    readonly Queue<double> sizes = new();

    public Usage Combine(Usage? saved)
    {
        var result = new Usage { Pending = Values };
        if (saved != null) result.Merge(saved);
        result.Merge(Values);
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
