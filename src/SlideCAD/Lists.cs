using SlideCAD.Core;
using SlideCAD.PowerPoint;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using System.Diagnostics;

namespace SlideCAD;

sealed class RecentStore
{
    static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SlideCAD", "recent.json");
    public List<string> Fonts { get; set; } = [];
    public Dictionary<ColorTarget, List<Rgb>> Colors { get; set; } = new();
    public static RecentStore Load()
    {
        try
        {
            using var file = File.OpenRead(FileName);
            if (file.Length > 32 * 1024) return new();
            var data = JsonSerializer.Deserialize<RecentStore>(file);
            if (data is { Fonts.Count: <= 8, Colors.Count: <= 3 }
                && data.Fonts.All(f => f is { Length: > 0 and <= 128 })
                && data.Colors.All(p => Enum.IsDefined(p.Key) && p.Value is { Count: <= 8 })) return data;
        }
        catch (Exception) { }
        return new();
    }
    public void Add(FormatChange change)
    {
        if (change is ColorChange(var target, { } color))
            Colors[target] = Colors.GetValueOrDefault(target, []).Prepend(color).Distinct().Take(8).ToList();
        else if (change is FontChange f && f.Name.Length is > 0 and <= 128) Fonts = Fonts.Prepend(f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        else return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName, JsonSerializer.Serialize(this));
        }
        catch (Exception e) { Metrics.Log("RecentError", code: e.HResult); }
    }
}

sealed partial class App
{
    readonly Lazy<RecentStore> recent = new(RecentStore.Load);
    // Only edits made here since the last save. Never mutate the saved snapshot.
    readonly Dictionary<(nint Window, int Slide), (PendingUsage Pending, DateTime Updated)> slides = new();
    async void Preview(long stamp) => toolbar.Preview(stamp, await link.ReadFormat(stamp));

    async void OpenList(Scene scene, ToolKind kind)
    {
        var cancel = toolbar.Open(kind);
        if (cancel.IsCancellationRequested) return;
        var key = (scene.PowerPointWindow, scene.SlideId);
        ColorTarget target = kind switch { ToolKind.TextColor => ColorTarget.Text, ToolKind.Fill => ColorTarget.Fill, _ => ColorTarget.Line };
        var colors = recent.Value.Colors.GetValueOrDefault(target, []);
        toolbar.Populate(slides.GetValueOrDefault(key).Pending?.Values ?? new Usage(), null, colors, "", "", recent.Value.Fonts);
        var (saved, notice) = await GetDocument(scene, cancel);
        if (cancel.IsCancellationRequested) return;
        var slide = saved?.Slide ?? new Usage();
        if (slides.TryGetValue(key, out var added))
        {
            var combined = new Usage();
            combined.Merge(slide);
            combined.Merge(added.Pending.Values);
            slide = combined;
        }
        string missing = saved is { Slide: null } ? "저장하면 이 슬라이드 목록이 보입니다" : "";
        toolbar.Populate(slide, saved?.Document, colors, missing, notice, recent.Value.Fonts);
    }
    async void ApplyFormat(long stamp, FormatChange change)
    {
        if (latest is not { } scene || scene.Stamp != stamp) return;
        long start = Stopwatch.GetTimestamp();
        var result = await link.Apply(new(stamp, [], change));
        Metrics.Log("ApplyFormat", scene.Selection.Length, Stopwatch.GetElapsedTime(start).TotalMilliseconds, (int)result);
        if (result == ApplyResult.Applied)
        {
            recent.Value.Add(change);
            var key = (scene.PowerPointWindow, scene.SlideId);
            var pending = slides.GetValueOrDefault(key).Pending ?? new PendingUsage();
            if (pending.Remember(change))
            {
                if (slides.Count >= 32 && !slides.ContainsKey(key))
                    slides.Remove(slides.MinBy(pair => pair.Value.Updated).Key);
                slides[key] = (pending, DateTime.UtcNow);
            }
        }
        toolbar.Result(stamp, result == ApplyResult.Applied, result == ApplyResult.SelectionChanged);
    }
}
