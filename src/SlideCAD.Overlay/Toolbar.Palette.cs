using static SlideCAD.Overlay.Theme;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using SlideCAD.Core;

namespace SlideCAD.Overlay;

public sealed partial class Toolbar
{
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    readonly DispatcherTimer outside = new() { Interval = TimeSpan.FromMilliseconds(40) };
    CancellationTokenSource? lifetime;
    FormatNow now = new();
    StackPanel groups = new();
    ToolKind active;
    public event Action<long, FormatChange>? Apply;
    static ColorTarget Target(ToolKind k) => k switch
    {
        ToolKind.Fill => ColorTarget.Fill,
        ToolKind.TextColor => ColorTarget.Text,
        _ => ColorTarget.Line
    };
    static Brush Ink(Rgb c) => Swatch(c);
    static Border Chip(Rgb? c, bool selected = false) => new()
    {
        Width = Badge,
        CornerRadius = new(Radius),
        Height = Badge,
        Margin = new(DotMargin),
        BorderThickness = new(selected ? Outline : StrokeWidth),
        BorderBrush = selected ? Accent : HintText,
        Background = c is { } color ? Ink(color) : Hover,
        Child = c == null ? new TextBlock { Text = "╱╱", Foreground = HintText } : null
    };
    public void Preview(long id, FormatNow format)
    {
        if (panel == null || id != stamp || list != null) return;
        now = format;
        foreach (var (kind, b) in buttons)
        {
            if (kind == ToolKind.Size) { b.Content = now.Size?.ToString("0.#", Invariant) ?? "　"; b.ToolTip = "글자 크기"; continue; }
            if (kind == ToolKind.Font)
            {
                b.Content = new TextBlock
                {
                    Text = now.Font ?? "",
                    Width = PreviewWidth,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontFamily = string.IsNullOrWhiteSpace(now.Font) ? SystemFonts.MessageFontFamily : new FontFamily(now.Font)
                };
                b.ToolTip = "글꼴";
                continue;
            }
            if (kind < ToolKind.TextColor || kind is ToolKind.EqualWidth or ToolKind.EqualHeight) continue;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = kind switch { ToolKind.Fill => "채우기", ToolKind.TextColor => "글자", ToolKind.Outline => "테두리", _ => "선" }, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Chip(now.For(Target(kind))));
            b.Content = row;
        }
        Place(panel, Bounds);
    }
    void CloseList()
    {
        refreshFonts = null;
        outside.Stop();
        outside.Tick -= CheckOutside;
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        var w = list;
        list = null;
        if (w == null) return;
        // Detach the closed visual tree and its callbacks even if no other list opens.
        groups = new();
        slideFonts = new();
        docFonts = null;
        recentFonts = [];
        w.Hide();
        w.Close();
    }
    void CheckOutside(object? sender, EventArgs e)
    {
        if (GetAsyncKeyState(27) < 0 || (GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0)
            && list?.IsMouseOver != true && panel?.IsMouseOver != true) Collapse();
    }
    public CancellationToken Open(ToolKind kind)
    {
        CloseList();
        if (panel == null) return new(true);
        active = kind;
        slideMessage = docMessage = "";
        lifetime = new();
        var token = lifetime.Token;
        var w = list = Create();
        StyleWindow(w);
        var root = new StackPanel { Width = ListWidth, Background = Paper };
        var input = new TextBox { MaxLength = 64, Padding = new(Pad), Margin = new(Radius) };
        input.PreviewMouseDown += (_, _) => { w.Activate(); input.Focus(); };
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Collapse(); } };
        w.Deactivated += (_, _) => { if (list == w) Collapse(); };
        if (kind == ToolKind.Font) FontList(root, input, token);
        else if (kind == ToolKind.Size) SizeGrid(root, input, token);
        else if (kind >= ToolKind.TextColor)
        {
            var target = Target(kind);
            var color = now.For(target);
            var header = new DockPanel();
            header.Children.Add(Chip(color));
            input.Text = color?.ToString() ?? "";
            input.ToolTip = "HEX 색 입력";
            input.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                if (ColorText.TryParseHex(input.Text) is { } c) Submit(new ColorChange(target, c));
                else input.BorderBrush = Theme.Ink;
            };
            header.Children.Add(input);
            root.Children.Add(header);
            if (target != ColorTarget.Text)
            {
                var none = new Button { Content = "없음", Margin = new(Radius) };
                none.Click += (_, _) => Submit(new ColorChange(target, null));
                root.Children.Add(none);
            }
        }
        root.Children.Add(groups);
        w.Content = new Border
        {
            BorderBrush = BorderInk,
            BorderThickness = Pixel(w.Scale),
            CornerRadius = new(PanelRadius),
            Padding = new(Gap),
            Background = Paper,
            Child = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(0, Math.Min(ListHeight, pane.Height / w.Scale - 2)) }
        };
        Place(w, panel.Bounds);
        outside.Tick += CheckOutside;
        outside.Start();
        return token;
    }
    void Submit(FormatChange change)
    {
        if (list == null) return;
        CloseList();
        Apply?.Invoke(stamp, change);
    }
    void Heading(string name) => groups.Children.Add(new TextBlock { Text = name, FontSize = HintSize, Margin = new(Radius), Foreground = HintText });
    public void Populate(Usage slide, Usage? doc, IEnumerable<Rgb> recent, string notice, string docNotice, IEnumerable<string> fonts)
    {
        if (list == null || panel == null) return;
        groups.Children.Clear();
        if (active == ToolKind.Font)
        {
            slideFonts = slide; docFonts = doc; recentFonts = fonts.ToArray();
            slideMessage = notice; docMessage = docNotice;
            refreshFonts?.Invoke();
            return;
        }
        if (active == ToolKind.Size)
        {
            var sizes = Palette.Sizes(slide, doc);
            SizeSection("이 슬라이드", sizes.Slide);
            if (notice != "") Heading(notice);
            if (docNotice != "") Heading(docNotice);
            SizeSection("이 문서", sizes.Document);
            Place(list, panel.Bounds);
            return;
        }
        var target = Target(active);
        var colors = Palette.Colors(slide, doc, recent, target);
        void Section(string name, Rgb[] values)
        {
            if (values.Length == 0) return;
            Heading(name);
            var row = new WrapPanel();
            foreach (var value in values)
            {
                var b = new Button { Content = Chip(value, now.For(target) == value), ToolTip = value.ToString(), Padding = new(0), BorderThickness = new(0) };
                b.Click += (_, _) => Submit(new ColorChange(target, value));
                row.Children.Add(b);
            }
            groups.Children.Add(row);
        }
        Section("이 슬라이드", colors.Slide);
        if (notice != "") Heading(notice);
        if (docNotice != "") Heading(docNotice);
        Section("이 문서", colors.Document);
        Section("최근 사용", colors.Recent);
        Place(list, panel.Bounds);
    }
}
