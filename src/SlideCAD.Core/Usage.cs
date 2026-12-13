using System.Globalization;

namespace SlideCAD.Core;

public enum ColorTarget { Text, Fill, Line }
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}

public static class ColorText
{
    public static Rgb? TryParseHex(string input)
    {
        string s = input.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3) s = string.Concat(s.Select(c => new string(c, 2)));
        return s.Length == 6 && s.All(char.IsAsciiHexDigit) && int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n)
            ? new((byte)(n >> 16), (byte)(n >> 8), (byte)n) : null;
    }
}

public sealed class Usage
{
    internal Usage? Pending { get; init; }
    public Dictionary<string, int> Fonts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<double, int> Sizes { get; } = new();
    public Dictionary<(ColorTarget Target, Rgb Value), int> Colors { get; } = new();
    public void Add(ColorTarget target, Rgb value) => Count(Colors, (target, value));
    public void Add(string? font)
    {
        if (!string.IsNullOrWhiteSpace(font) && !font.StartsWith('+')) Count(Fonts, font);
    }
    public void Add(double size)
    {
        if (size is >= 1 and <= 4000) Count(Sizes, size);
    }
    static void Count<T>(Dictionary<T, int> map, T key, int n = 1) where T : notnull =>
        map[key] = map.GetValueOrDefault(key) + n;
    public void Merge(Usage source)
    {
        foreach (var (k, n) in source.Fonts) Count(Fonts, k, n);
        foreach (var (k, n) in source.Sizes) Count(Sizes, k, n);
        foreach (var (k, n) in source.Colors) Count(Colors, k, n);
    }
}

public record Sections<T>(T[] Slide, T[] Document, T[] Recent);
public static partial class Palette
{
    public static Sections<Rgb> Colors(Usage slide, Usage? doc, IEnumerable<Rgb> recent, ColorTarget target)
    {
        HashSet<Rgb> seen = [];
        Rgb[] Top(Usage u, int n) => u.Colors.Where(p => p.Key.Target == target).OrderByDescending(p => p.Value)
            .Select(p => p.Key.Value).Where(seen.Add).Take(n).ToArray();
        var first = Top(slide, 10);
        if (doc?.Pending is { } pending)
            seen.ExceptWith(pending.Colors.Keys.Where(k => k.Target == target).Select(k => k.Value));
        return new(first, doc == null ? [] : Top(doc, 16), recent.Where(seen.Add).Take(8).ToArray());
    }
}
