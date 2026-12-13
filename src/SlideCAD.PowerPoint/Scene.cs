using System.Collections.Immutable;
using SlideCAD.Core;

namespace SlideCAD.PowerPoint;

public enum LinkState { Off, Waiting, Attached, Busy }

// Physical screen pixels, laid out like the Win32 RECT so it can be passed to GetWindowRect.
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom);

// Slide point (u, v) is at screen pixel (X + u * ScaleX, Y + v * ScaleY).
public readonly record struct SlideToScreen(double X, double Y, double ScaleX, double ScaleY);

// An immutable snapshot handed from the PowerPoint thread to the UI thread.
// Stamp changes whenever the window, slide or selected geometry changes; an edit is applied only
// against the stamp it was started from. Started is a Stopwatch timestamp for latency logs.
public sealed record Scene(
    LinkState State,
    bool Visible,
    nint PowerPointWindow,
    ScreenRect Pane,
    SlideToScreen Transform,
    ImmutableArray<ShapeBox> Selection,
    long Stamp,
    long Started)
{
    public SelectionFacts Facts { get; init; } = new(SelectionMode.None, []);
    public int SlideId { get; init; }
}
