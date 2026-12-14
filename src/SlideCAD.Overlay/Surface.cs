using static SlideCAD.Overlay.Theme;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SlideCAD.Overlay;

// A borderless transparent window owned by PowerPoint's main window, so it stays just above
// PowerPoint in z-order and minimises with it (ADR 0004). Positions are physical pixels.
internal sealed class Surface : Window
{
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_NOSIZE = 0x0001;

    [DllImport("user32")] static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32")] static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);

    public nint Handle { get; }
    readonly nint owner;

    // Device pixels per WPF unit on the monitor the window is on.
    public static double ScaleFor(nint hwnd) => GetDpiForWindow(hwnd) / 96d;
    // PowerPoint's monitor, not this window's: a new window starts on the primary monitor and
    // only takes PowerPoint's DPI once placed, so sizes measured before that would be clipped.
    public double Scale => ScaleFor(owner);

    // clickThrough: every click passes to PowerPoint (the line layer). Number boxes take clicks.
    public Surface(nint owner, bool clickThrough)
    {
        this.owner = owner;
        FontFamily = Face;
        FontSize = Body;
        Foreground = TextInk;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Clear;
        Width = StrokeWidth;
        Height = StrokeWidth;
        Handle = new WindowInteropHelper(this) { Owner = owner }.EnsureHandle();
        if (clickThrough)
            SetWindowLong(Handle, GWL_EXSTYLE, GetWindowLong(Handle, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);
    }

    public Rect Bounds { get; private set; }
    public void Place(int x, int y, int width, int height)
    {
        Bounds = new(x, y, width, height);
        if (!IsVisible) Show();
        // Move first, size second. Moving onto a monitor with another DPI makes Windows and WPF
        // rescale the window by the DPI ratio, which would undo a size already set for that
        // monitor (callers size with PowerPoint's DPI). Once there, the size is applied as given.
        SetWindowPos(Handle, 0, x, y, 0, 0, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSIZE);
        SetWindowPos(Handle, 0, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE);
    }
}
