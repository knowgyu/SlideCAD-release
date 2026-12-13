using System.IO.Compression;
using System.Xml;
using System.Globalization;
using SlideCAD.Core;

namespace SlideCAD.Documents;

public enum ReadFailure { None, NotZip, Io, TooLarge, Cancelled }

public sealed record SavedValues(Usage Document, Usage? Slide);

public static class DocumentUsage
{
    const int Limit = 32 * 1024 * 1024;
    static bool Page(ZipArchiveEntry entry) => entry.Length <= Limit &&
        System.Text.RegularExpressions.Regex.IsMatch(entry.FullName, @"^ppt/slides/slide[0-9]+\.xml\z");

    const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    static XmlReader Reader(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), new XmlReaderSettings
    {
        CloseInput = true,
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = Limit
    });

    public static Usage? Read(string path, CancellationToken cancel) => ReadSaved(path, 0, cancel)?.Document;

    // SlideID stays stable when the slide order and part numbers differ.
    static ZipArchiveEntry? FindSlide(ZipArchive zip, int id, CancellationToken cancel)
    {
        if (id <= 0 || zip.GetEntry("ppt/presentation.xml") is not { Length: <= Limit } main ||
            zip.GetEntry("ppt/_rels/presentation.xml.rels") is not { Length: <= Limit } rels) return null;
        const string relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        string? key = null;
        using (var r = Reader(main))
            while (r.Read())
            {
                cancel.ThrowIfCancellationRequested();
                if (r.NodeType != XmlNodeType.Element || r.LocalName != "sldId" ||
                    !int.TryParse(r["id"], out int saved) || saved != id) continue;
                key = r.GetAttribute("id", relationships);
                break;
            }
        if (key == null) return null;
        using var links = Reader(rels);
        while (links.Read())
        {
            cancel.ThrowIfCancellationRequested();
            if (links.NodeType != XmlNodeType.Element || links.LocalName != "Relationship" ||
                links["Id"] != key || links["Type"] != relationships + "/slide" ||
                links["TargetMode"] == "External" || links["Target"] is not { } target) continue;
            var part = target.StartsWith('/') ? target[1..] : "ppt/" + target;
            return zip.GetEntry(part) is { } entry && Page(entry) ? entry : null;
        }
        return null;
    }

    public static SavedValues? ReadSaved(string path, int slideId, CancellationToken cancel, Usage? cachedDocument = null) =>
        ReadSaved(path, slideId, cancel, out _, cachedDocument);

    public static SavedValues? ReadSaved(string path, int slideId, CancellationToken cancel,
        out ReadFailure failure, Usage? cachedDocument = null)
    {
        failure = ReadFailure.None;
        try
        {
            cancel.ThrowIfCancellationRequested();
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.ReadByte() != 'P' || file.ReadByte() != 'K') throw new InvalidDataException();
            file.Position = 0;
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var current = FindSlide(zip, slideId, cancel);
            var theme = new Dictionary<string, string>();
            if (zip.GetEntry("ppt/theme/theme1.xml") is { Length: <= Limit } first)
            {
                using var tr = Reader(first);
                string parent = "", prefix = "";
                while (tr.Read())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (tr.NodeType != XmlNodeType.Element || tr.NamespaceURI != Drawing) continue;
                    string name = tr.LocalName;
                    if (name is "majorFont" or "minorFont") prefix = name == "majorFont" ? "+mj-" : "+mn-";
                    if (name is "latin" or "ea" && tr["typeface"] is { Length: > 0 } face)
                        theme[prefix + (name == "latin" ? "lt" : "ea")] = face;
                    if (name == "font" && tr["script"] == "Hang" && tr["typeface"] is { } hang)
                        theme.TryAdd(prefix + "ea", hang);
                    if (name is "srgbClr" or "sysClr" && tr[name == "srgbClr" ? "val" : "lastClr"] is { } value)
                        theme[parent] = value;
                    parent = name;
                }
            }
            Usage? ReadPage(ZipArchiveEntry part)
            {
                using var reader = Reader(part);
                var single = new Usage();
                Slide(reader, theme, single, cancel);
                return single.Fonts.Count > 512 || single.Sizes.Count + single.Colors.Count > 4096 ? null : single;
            }
            var selected = current == null ? null : ReadPage(current);
            if (current != null && selected == null) throw new OverflowException();
            if (cachedDocument != null) return new(cachedDocument, selected);

            var usage = new Usage();
            if (selected != null) usage.Merge(selected);
            int pages = selected == null ? 0 : 1;
            foreach (var entry in zip.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                if (entry == current || !Page(entry)) continue;
                using var r = Reader(entry);
                Slide(r, theme, usage, cancel);
                pages++;
                if (usage.Fonts.Count > 512 || usage.Sizes.Count + usage.Colors.Count > 4096) throw new OverflowException();
            }
            return pages == 0 ? null : new(usage, selected);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException
            or ArgumentException or NotSupportedException or OperationCanceledException or OverflowException)
        {
            failure = e switch
            {
                OperationCanceledException => ReadFailure.Cancelled,
                InvalidDataException => ReadFailure.NotZip,
                OverflowException => ReadFailure.TooLarge,
                IOException io when (io.HResult & 65535) is 32 or 33 => ReadFailure.None,
                IOException or UnauthorizedAccessException => ReadFailure.Io,
                _ => ReadFailure.None
            };
            return null;
        }
    }

    static void Slide(XmlReader r, Dictionary<string, string> theme, Usage usage, CancellationToken cancel)
    {
        string[] stack = new string[128];
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            cancel.ThrowIfCancellationRequested();
            // Stop inside a large slide, before the dictionaries can grow for the whole XML part.
            if (usage.Fonts.Count > 512 || usage.Sizes.Count + usage.Colors.Count > 4096)
                throw new OverflowException();
            int d = r.Depth;
            if (d >= stack.Length) throw new InvalidDataException();
            string name = stack[d] = r.LocalName;
            if (r.NamespaceURI != Drawing || d == 0) continue;
            string parent = stack[d - 1];
            if (name is "rPr" or "defRPr" or "endParaRPr" && int.TryParse(r["sz"], out int size))
                usage.Add(size / 100d);
            if (name is "latin" or "ea" && parent is "rPr" or "defRPr" or "endParaRPr" && r["typeface"] is { } face)
            {
                var resolved = theme.GetValueOrDefault(face, face);
                if (resolved.Length <= 128) usage.Add(resolved);
            }
            if (name != "solidFill") continue;
            ColorTarget? target = parent switch
            {
                "rPr" or "defRPr" or "endParaRPr" => ColorTarget.Text,
                "spPr" or "tcPr" => ColorTarget.Fill,
                "ln" or "lnL" or "lnR" or "lnT" or "lnB" => ColorTarget.Line,
                _ => null
            };
            if (target == null) continue;
            using var sub = r.ReadSubtree();
            Rgb? color = null;
            while (sub.Read())
            {
                cancel.ThrowIfCancellationRequested();
                if (sub.NodeType != XmlNodeType.Element || sub.Depth == 0) continue;
                var v = sub["val"] ?? "";
                if (sub.LocalName == "schemeClr")
                {
                    var key = v switch { "tx1" => "dk1", "tx2" => "dk2", "bg1" => "lt1", "bg2" => "lt2", _ => v };
                    color = ColorText.TryParseHex(theme.GetValueOrDefault(key, ""));
                }
                else if (sub.LocalName == "srgbClr") color = ColorText.TryParseHex(v);
                else if (sub.LocalName == "alpha") continue;
                else if (color is { } c && int.TryParse(v, out int amount) && sub.LocalName is "lumOff" or "lumMod")
                    color = Luminance(c, amount / 100000d, sub.LocalName == "lumOff");
                else color = null;
            }
            if (color is { } rgb) usage.Add(target.Value, rgb);
        }
    }

    static Rgb Luminance(Rgb c, double factor, bool offset)
    {
        double min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255d, max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255d;
        double old = (min + max) / 2, next = Math.Clamp(offset ? old + factor : old * factor, 0, 1);
        double ratio = old is 0 or 1 ? 0 : Math.Min(next, 1 - next) / Math.Min(old, 1 - old);
        byte Channel(byte channel) => (byte)Math.Clamp(Math.Round(255 * next + (channel - 255 * old) * ratio), 0, 255);
        return new(Channel(c.R), Channel(c.G), Channel(c.B));
    }
}
