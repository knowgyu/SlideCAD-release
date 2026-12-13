using System.Windows.Media;
using SlideCAD.Core;

namespace SlideCAD.Overlay;

public static class FontCatalog
{
    static readonly Lazy<Task<FontName[]>> Installed = new(() => Task.Run(() =>
        Fonts.SystemFontFamilies.Select(f =>
        {
            var aliases = f.FamilyNames.Values.Append(f.Source).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var ko = f.FamilyNames.FirstOrDefault(p => p.Key.IetfLanguageTag == "ko-KR").Value;
            return new FontName(ko ?? f.Source, aliases);
        }).OrderBy(f => f.Name).ToArray()));

    public static Task<FontName[]> Get() => Installed.Value;

    public static bool Korean(string name)
    {
        try
        {
            var face = new Typeface(name);
            return face.TryGetGlyphTypeface(out var glyphs) && glyphs.CharacterToGlyphMap.TryGetValue('가', out var index) && index != 0;
        }
        catch (Exception) { return false; }
    }
}
