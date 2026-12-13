using System.Runtime.InteropServices;
using System.Text;

namespace SlideCAD.PowerPoint;

static class Native
{
    public const int VK_LBUTTON = 1;
    // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2: PowerPoint coordinate calls then return physical pixels.
    public const nint PerMonitorAwareV2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }

    public delegate bool EnumWindowsProc(nint hwnd, nint data);

    [DllImport("oleaut32.dll", PreserveSig = false)]
    public static extern void GetActiveObject(ref Guid clsid, nint reserved, [MarshalAs(UnmanagedType.IUnknown)] out object value);

    [DllImport("user32")] public static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32")] public static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] public static extern bool GetWindowRect(nint hwnd, out ScreenRect rect);
    [DllImport("user32")] public static extern bool EnumChildWindows(nint hwnd, EnumWindowsProc callback, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassName(nint hwnd, StringBuilder name, int size);
    [DllImport("user32")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] public static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
}
