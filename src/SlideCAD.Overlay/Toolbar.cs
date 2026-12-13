using SlideCAD.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Input;

namespace SlideCAD.Overlay;

public sealed partial class Toolbar
{
    Surface? handle, panel, list;
    Rect pane;
    nint owner;
    long stamp;
    int hoverVersion;
    ToolKind[] tools = [];
    readonly Dictionary<ToolKind, Button> buttons = new();
    public event Action<long>? Expanded;
    public event Action<long, ToolKind>? Click;
    public Rect Bounds => handle?.Bounds ?? Rect.Empty;
    public void Hide()
    {
        Collapse();
        handle?.Close();
        handle = null;
    }
    void Collapse()
    {
        CloseList();
        panel?.Close();
        panel = null;
        buttons.Clear();
    }
    Surface Create()
    {
        var w = new Surface(owner, false);
        HwndSource.FromHwnd(w.Handle)?.AddHook((nint h, int m, nint a, nint b, ref bool handled) =>
        {
            if (m != 0x21) return 0;
            handled = true;
            return 3;
        });
        w.MouseEnter += (_, _) => hoverVersion++;
        w.MouseLeave += async (_, _) =>
        {
            int version = ++hoverVersion;
            await Task.Delay(400);
            if (version == hoverVersion && handle?.IsMouseOver != true && panel?.IsMouseOver != true && list == null) Collapse();
        };
        return w;
    }
    public void Show(OverlayModel model, SelectionFacts facts, IEnumerable<Rect> labels)
    {
        Hide();
        now = new();
        tools = Tools.For(facts);
        owner = model.Owner;
        stamp = model.Stamp;
        pane = new(model.PaneLeft, model.PaneTop, model.PaneWidth, model.PaneHeight);
        if (tools.Length == 0 || pane.Width < 16 || pane.Height < 16) return;
        double right = model.Selection.Max(b => b.Left + b.Width), top = model.Selection.Min(b => b.Top);
        if (facts.Span is { } span) { right = span.Left + span.Width; top = span.Top; }
        int x = (int)Math.Clamp(Math.Round(model.SlideX + model.ScaleX * right) + 8, pane.Left, pane.Right - 16);
        int y = (int)Math.Clamp(Math.Round(model.SlideY + model.ScaleY * top) - 24, pane.Top, pane.Bottom - 16);
        while (labels.Any(r => r.IntersectsWith(new Rect(x, y, 16, 16))))
        {
            if (y - 18 >= pane.Top) y -= 18;
            else if (x - 18 >= pane.Left) x -= 18;
            else return;
        }
        var w = handle = Create();
        w.Cursor = Cursors.Hand;
        w.Content = new Border
        {
            Background = Brushes.RoyalBlue,
            CornerRadius = new(3),
            Child = new TextBlock
            {
                Text = "••",
                FontSize = 12 / w.Scale,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        w.MouseEnter += async (_, _) => { int version = hoverVersion; await Task.Delay(150); if (version == hoverVersion && handle == w && w.IsMouseOver) Expand(); };
        w.MouseLeftButtonDown += (_, _) => Expand();
        w.Place(x, y, 16, 16);
    }
    void Place(Surface w, Rect anchor)
    {
        var content = (FrameworkElement)w.Content;
        content.Measure(new Size(pane.Width / w.Scale, pane.Height / w.Scale));
        int width = (int)Math.Min(pane.Width, Math.Ceiling(content.DesiredSize.Width * w.Scale));
        int height = (int)Math.Min(pane.Height, Math.Ceiling(content.DesiredSize.Height * w.Scale));
        w.Place((int)Math.Clamp(anchor.Right - width, pane.Left, pane.Right - width),
            (int)(anchor.Top - height >= pane.Top ? anchor.Top - height : Math.Min(anchor.Bottom, pane.Bottom - height)), width, height);
    }
    void Expand()
    {
        if (panel != null || handle == null) return;
        panel = Create();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.White };
        string[] names = ["⇄", "글꼴", "크기", "글자색", "채우기", "테두리", "선 색"];
        foreach (var tool in tools)
        {
            var b = new Button
            {
                Content = names[(int)tool],
                Padding = new(8, 5, 8, 5),
                Background = Brushes.White,
                BorderBrush = Brushes.LightSteelBlue,
                Focusable = false
            };
            buttons[tool] = b;
            b.Click += (_, _) => Click?.Invoke(stamp, tool);
            row.Children.Add(b);
        }
        panel.Content = row;
        Place(panel, handle.Bounds);
        Expanded?.Invoke(stamp);
    }
    public void Result(long id, bool ok, bool stale)
    {
        if (stamp != id || panel == null) return;
        CloseList();
        if (ok) { Collapse(); return; }
        panel.Content = new TextBlock { Text = stale ? "선택이 바뀌어 취소됨" : "적용 못 함", Background = Brushes.White, Padding = new(6) };
        Place(panel, Bounds);
    }
}
