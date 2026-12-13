namespace SlideCAD.PowerPoint;

public sealed partial class PowerPointLink
{
    bool dragging;

    // FR-17: while the left button is held inside the slide pane, hide the dimensions and stop
    // reading; read again on release. Polls the button state instead of a global mouse hook (NFR-42).
    void CheckMouse()
    {
        if (last == null) return;
        bool buttonDown = Native.GetAsyncKeyState(Native.VK_LBUTTON) < 0;

        if (dragging && !buttonDown)
        {
            dragging = false;
            Refresh();
        }
        else if (!dragging && buttonDown && Native.GetCursorPos(out var cursor)
            && !OverOwnWindow(cursor) && Contains(last.Pane, cursor))
        {
            dragging = true;
            Publish(last with { Visible = false });
        }
    }

    // A press on one of SlideCAD's own number boxes is not a drag in PowerPoint.
    static bool OverOwnWindow(Native.Point point)
    {
        Native.GetWindowThreadProcessId(Native.WindowFromPoint(point), out var processId);
        return processId == Environment.ProcessId;
    }

    static bool Contains(ScreenRect rect, Native.Point point) =>
        point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom;
}
