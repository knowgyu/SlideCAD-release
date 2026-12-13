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
    bool belowSelection;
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
        if (tools.Length == 0) return;
        var box = Rect.Empty;
        foreach (var b in model.Selection)
            box.Union(new Rect(model.SlideX + model.ScaleX * b.Left, model.SlideY + model.ScaleY * b.Top,
                model.ScaleX * b.Width, model.ScaleY * b.Height));
        if (box.IsEmpty) return;
        double? textRight = null;
        if (facts.Span is { } span)
        {
            var text = new Rect(model.SlideX + model.ScaleX * span.Left, model.SlideY + model.ScaleY * span.Top,
                model.ScaleX * span.Width, model.ScaleY * span.Height);
            textRight = text.Right;
            box.Union(text);
        }
        var bounds = HandlePlacement.Find(pane, box, textRight, Surface.ScaleFor(owner), labels.ToArray());
        if (bounds.IsEmpty) return;
        belowSelection = bounds.Top > box.Bottom;
        var w = handle = Create();
        w.Cursor = Cursors.Hand;
        var dots = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        for (int i = 0; i < 3; i++)
            dots.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 5, Height = 5, Margin = new Thickness(2, 0, 2, 0), Fill = Brushes.White
            });
        w.Content = new Border
        {
            Background = Brushes.RoyalBlue, BorderBrush = Brushes.White, BorderThickness = new(1),
            CornerRadius = new(7), Child = dots
        };
        w.MouseEnter += async (_, _) => { int version = hoverVersion; await Task.Delay(150); if (version == hoverVersion && handle == w && w.IsMouseOver) Expand(); };
        w.MouseLeftButtonDown += (_, _) => Expand();
        w.Place((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height);
    }
    void Place(Surface w, Rect anchor)
    {
        var content = (FrameworkElement)w.Content;
        content.Measure(new Size(pane.Width / w.Scale, pane.Height / w.Scale));
        int width = (int)Math.Min(pane.Width, Math.Ceiling(content.DesiredSize.Width * w.Scale));
        int height = (int)Math.Min(pane.Height, Math.Ceiling(content.DesiredSize.Height * w.Scale));
        bool below = w == panel && belowSelection && anchor.Bottom + height <= pane.Bottom;
        w.Place((int)Math.Clamp(anchor.Right - width, pane.Left, pane.Right - width),
            (int)(!below && anchor.Top - height >= pane.Top ? anchor.Top - height : Math.Min(anchor.Bottom, pane.Bottom - height)), width, height);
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
