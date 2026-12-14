using static SlideCAD.Overlay.Theme;
using SlideCAD.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Input;

namespace SlideCAD.Overlay;

public sealed partial class Toolbar
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool GetCursorPos(out CursorPoint point);
    struct CursorPoint { public int X, Y; }
    Surface? handle, panel, list;
    Rect pane;
    Rect tableBounds;
    bool belowSelection;
    nint owner;
    long stamp;
    MeasureSystem units;
    public event Action<long, bool, Length?>? Equalize;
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
            if (version == hoverVersion && handle?.IsMouseOver != true && panel?.IsMouseOver != true && list == null && panel?.IsKeyboardFocusWithin != true) Collapse();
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
        units = model.Units;
        pane = new(model.PaneLeft, model.PaneTop, model.PaneWidth, model.PaneHeight);
        if (tools.Length == 0) return;
        var box = Rect.Empty;
        foreach (var b in model.Selection)
            box.Union(new Rect(model.SlideX + model.ScaleX * b.Left, model.SlideY + model.ScaleY * b.Top,
                model.ScaleX * b.Width, model.ScaleY * b.Height));
        if (box.IsEmpty) return;
        tableBounds = facts.TableBox == null ? Rect.Empty : box;
        double? textRight = null;
        Rect? tableText = null;
        Point? tableCursor = null;
        if (facts.Span is { } span)
        {
            var text = new Rect(model.SlideX + model.ScaleX * span.Left, model.SlideY + model.ScaleY * span.Top,
                model.ScaleX * span.Width, model.ScaleY * span.Height);
            textRight = text.Right;
            if (facts.TableBox != null) tableText = text;
            else box.Union(text);
        }
        else if (facts.TableBox != null && GetCursorPos(out var cursor) && Rect.Inflate(box, 2, 2).Contains(cursor.X, cursor.Y))
            // Read once per selection, never logged. Not a hook (NFR-42).
            tableCursor = new Point(cursor.X, cursor.Y);
        var bounds = HandlePlacement.Find(pane, box, textRight, Surface.ScaleFor(owner), labels.ToArray(), tableText, tableCursor);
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
                Width = Dot, Height = Dot, Margin = new Thickness(DotMargin, 0, DotMargin, 0), Fill = Dots
            });
        w.Content = new Border
        {
            Background = HandleFill, BorderBrush = Paper, BorderThickness = Pixel(w.Scale),
            CornerRadius = new(HandleRadius), Child = dots
        };
        var frame = (Border)w.Content;
        w.MouseEnter += (_,_) => frame.Background = HandleHover;
        w.MouseLeave += (_,_) => frame.Background = HandleFill;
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
        if (w == panel && !tableBounds.IsEmpty && tools.Any(t => t is ToolKind.EqualHeight or ToolKind.EqualWidth))
        {
            // Keep the row clear of both the cell contents and the height badges.
            if (anchor.Right + width <= pane.Right || anchor.Left - width >= pane.Left && anchor.Right <= tableBounds.Left)
            {
                int x = anchor.Right <= tableBounds.Left ? (int)anchor.Left-width : (int)anchor.Right;
                if (x >= pane.Left && (x >= tableBounds.Right || x+width <= tableBounds.Left))
                {
                    w.Place(x,(int)Math.Clamp(anchor.Top,pane.Top,pane.Bottom-height),width,height);
                    return;
                }
            }
            // A gap below the table keeps its bottom border and the last height tick visible.
            int under = (int)Math.Ceiling(tableBounds.Bottom + Gap * w.Scale);
            if (under + height <= pane.Bottom)
            {
                w.Place((int)Math.Clamp(anchor.Right-width,pane.Left,pane.Right-width),under,width,height);
                return;
            }
        }
        bool below = w == panel && belowSelection && anchor.Bottom + height <= pane.Bottom;
        w.Place((int)Math.Clamp(anchor.Right - width, pane.Left, pane.Right - width),
            (int)(!below && anchor.Top - height >= pane.Top ? anchor.Top - height : Math.Min(anchor.Bottom, pane.Bottom - height)), width, height);
    }
    internal void Expand()
    {
        if (panel != null || handle == null) return;
        panel = Create();
        StyleWindow(panel);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        string[] names = ["⇄", "글꼴", "크기", "글자색", "채우기", "테두리", "선 색", "너비 같게", "높이 같게"];
        foreach (var tool in tools)
        {
            var b = new Button
            {
                Content = names[(int)tool],
                Padding = new(Gap, 0, Gap, 0),
                BorderBrush = BorderInk,
                Focusable = false
            };
            buttons[tool] = b;
            bool equal = tool is ToolKind.EqualWidth or ToolKind.EqualHeight;
            bool column = tool == ToolKind.EqualWidth;
            if (equal) b.Click += (_,_) => Equalize?.Invoke(stamp,column,null);
            else b.Click += (_, _) => Click?.Invoke(stamp, tool);
            if (row.Children.Count > 0) row.Children.Add(new Border { Background = Divider,
                Width = StrokeWidth, Margin = new(0, CellRadius, 0, CellRadius) });
            row.Children.Add(b);
            if (!equal) continue;
            var input = new TextBox
            {
                Width = SizeWidth, Height = EditorHeight, MaxLength = 48,
                Margin = new(0,0,Radius,0), HorizontalContentAlignment = HorizontalAlignment.Center
            };
            DimensionOverlay.Numeric(input);
            input.PreviewMouseDown += (_,_) => { panel?.Activate(); input.Focus(); };
            input.KeyDown += (_,e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; Collapse(); return; }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (LengthText.Parse(input.Text,units) is { Pt: > 0 } value)
                    Equalize?.Invoke(stamp,column,value);
                else input.BorderBrush = Theme.Ink;
            };
            row.Children.Add(input);
        }
        panel.Content = new Border { Child = row, BorderBrush = BorderInk, BorderThickness = Pixel(panel.Scale),
            Background = Paper, CornerRadius = new(PanelRadius), Height = BarHeight, Padding = new(Radius,0,Radius,0) };
        Place(panel, handle.Bounds);
        Expanded?.Invoke(stamp);
    }
    public void Result(long id, bool ok, bool stale)
    {
        if (stamp != id || panel == null) return;
        CloseList();
        if (ok) { Collapse(); return; }
        panel.Content = new TextBlock { Text = stale ? "선택이 바뀌어 취소됨" : "적용 못 함", Background = Paper, Padding = new(CellRadius) };
        Place(panel, Bounds);
    }
}
