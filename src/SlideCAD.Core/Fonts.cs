using System.Globalization;

namespace SlideCAD.Core;

public record FontName(string Name, string[] Aliases);
public static class FontQuery
{
    public static IEnumerable<FontName> Match(string query, IEnumerable<FontName> names) =>
        names.Where(n => n.Aliases.Append(n.Name).Any(a => a.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)));

    public static bool Korean(string text) => text.Any(c => c is >= '가' and <= '힣' or >= 'ㄱ' and <= 'ㆎ' or >= '\u1100' and <= '\u11ff');
    public static string Current(string text, string latin, string east) => Korean(text) ? east : latin;
}

public static class FontSizes
{
    public static double? TryParse(string input)
    {
        string s = input.Trim();
        int dot = s.IndexOf('.');
        if (dot >= 0 && (dot == 0 || dot != s.Length - 2)) return null;
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 4000 ? n : null;
    }
}

public static partial class Palette
{
    public static Sections<string> Fonts(Usage slide, Usage? doc, IEnumerable<string> recent, Func<string, string>? canonical = null)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        string[] First(IEnumerable<string> names, int limit) => names.Select(n => canonical?.Invoke(n) ?? n).Where(seen.Add).Take(limit).ToArray();
        string[] Top(Usage u) => First(u.Fonts.OrderByDescending(p => p.Value).Select(p => p.Key), 10);
        var first = Top(slide);
        if (doc?.Pending is { } pending) seen.ExceptWith(pending.Fonts.Keys.Select(n => canonical?.Invoke(n) ?? n));
        return new(first, doc == null ? [] : Top(doc), First(recent, 8));
    }
    public static Sections<double> Sizes(Usage slide, Usage? doc)
    {
        HashSet<double> seen = [];
        double[] Top(Usage u) => u.Sizes.Keys.Order().Where(seen.Add).Take(12).ToArray();
        var first = Top(slide);
        if (doc?.Pending is { } pending) seen.ExceptWith(pending.Sizes.Keys);
        return new(first, doc == null ? [] : Top(doc), []);
    }
}
