using static SlideCAD.Overlay.Theme;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SlideCAD.Core;

namespace SlideCAD.Overlay;

public sealed partial class Toolbar
{
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    int wheel;
    Action? refreshFonts;

    void SizeGrid(StackPanel root, TextBox input, CancellationToken cancel)
    {
        var row = new DockPanel();
        Button Step(int dir)
        {
            var button = new Button { Content = dir < 0 ? "−" : "+", Width = HandleWidth, Margin = new(Radius) };
            button.Click += (_, _) => Submit(new SizeChange(null, dir));
            return button;
        }
        row.Children.Add(Step(-1));
        var plus = Step(1);
        DockPanel.SetDock(plus, Dock.Right);
        row.Children.Add(plus);
        input.Text = now.Size?.ToString("0.#", Invariant) ?? "";
        input.TextChanged += (_, _) => wheel++;
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (FontSizes.TryParse(input.Text) is { } n) Submit(new SizeChange(n));
            else input.BorderBrush = Theme.Ink;
        };
        input.PreviewMouseWheel += async (_, e) =>
        {
            e.Handled = true;
            if (FontSizes.TryParse(input.Text) is not { } value) return;
            double n = Math.Clamp(value + Math.Sign(e.Delta), 1, 4000);
            input.Text = n.ToString("0.#", Invariant);
            int turn = ++wheel;
            await Task.Delay(400);
            if (!cancel.IsCancellationRequested && turn == wheel) Submit(new SizeChange(n));
        };
        row.Children.Add(input);
        root.Children.Add(row);
    }

    void SizeSection(string title, double[] sizes)
    {
        if (sizes.Length == 0) return;
        Heading(title);
        var grid = new WrapPanel();
        foreach (double n in sizes)
        {
            var b = new Button
            {
                Content = n.ToString("0.##", Invariant),
                Width = SizeWidth,
                Padding = new(DotMargin),
                Margin = new(DotMargin),
                BorderBrush = Accent
            };
            if (now.Size == n) b.Background = Press;
            b.Click += (_, _) => Submit(new SizeChange(n));
            grid.Children.Add(b);
        }
        groups.Children.Add(grid);
    }

    sealed record FontRow(string Title, string Name, bool Available);
    FontName[] installed = [];
    Usage slideFonts = new();
    Usage? docFonts;
    string[] recentFonts = [];
    string slideMessage = "", docMessage = "";

    async void FontList(StackPanel root, TextBox input, CancellationToken cancel)
    {
        input.ToolTip = "글꼴 검색";
        root.Children.Add(input);
        var box = new ListBox { Height = FontRows, DisplayMemberPath = "Title", BorderThickness = new(0) };
        VirtualizingPanel.SetIsVirtualizing(box, true);
        VirtualizingPanel.SetCacheLength(box, new VirtualizationCacheLength(0));
        VirtualizingPanel.SetVirtualizationMode(box, VirtualizationMode.Recycling);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, Template(typeof(ListBoxItem))));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Paper));
        style.Triggers.Add(new Trigger { Property = UIElement.IsEnabledProperty, Value = false,
            Setters = { new Setter(Control.ForegroundProperty, HintText), new Setter(Control.FontSizeProperty, HintSize) } });
        style.Setters.Add(new Setter(Control.FontFamilyProperty, new Binding("Name")));
        style.Setters.Add(new Setter(UIElement.IsEnabledProperty, new Binding("Available")));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(CellRadius, Radius, CellRadius, Radius)));
        box.ItemContainerStyle = style;
        root.Children.Add(box);
        void Choose(FontRow row)
        {
            if (row.Available && !cancel.IsCancellationRequested) Submit(new FontChange(row.Name, FontCatalog.Korean(row.Name)));
        }
        box.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(box, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: FontRow f }) Choose(f);
        };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && box.SelectedItem is FontRow f) Choose(f);
            if (e.Key is not (Key.Up or Key.Down)) return;
            e.Handled = true;
            int dir = e.Key == Key.Up ? -1 : 1;
            for (int i = box.SelectedIndex < 0 ? (dir < 0 ? box.Items.Count - 1 : 0) : box.SelectedIndex + dir; i >= 0 && i < box.Items.Count; i += dir)
                if (box.Items[i] is FontRow { Available: true })
                {
                    box.SelectedIndex = i;
                    box.ScrollIntoView(box.SelectedItem);
                    break;
                }
        };
        installed = await FontCatalog.Get();
        if (cancel.IsCancellationRequested) return;
        var aliases = new Dictionary<string, FontName>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in installed) foreach (string alias in item.Aliases.Append(item.Name)) aliases[alias] = item;
        string Canonical(string name) => aliases.GetValueOrDefault(name)?.Name ?? name;
        void Render()
        {
            if (cancel.IsCancellationRequested) return;
            var rows = new List<FontRow>();
            string query = input.Text.Trim();
            string current = Canonical(now.Font ?? "");
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            void Section(string title, IEnumerable<string> names)
            {
                bool first = true;
                foreach (var name in names)
                {
                    var family = aliases.GetValueOrDefault(name);
                    if (query != "" && !FontQuery.Match(query, [family ?? new(name, [])]).Any()) continue;
                    if (!seen.Add(name)) continue;
                    if (first) rows.Add(new(title, "Malgun Gothic", false));
                    first = false;
                    rows.Add(new((current == name ? "✓ " : "") + name + (family == null ? "  없음" : ""), name, family != null));
                }
            }
            var p = Palette.Fonts(slideFonts, docFonts, recentFonts, Canonical);
            Section("이 슬라이드", p.Slide);
            if (slideMessage != "") rows.Add(new(slideMessage, "Malgun Gothic", false));
            seen.ExceptWith(p.Document);
            Section("이 문서", p.Document);
            if (docMessage != "") rows.Add(new(docMessage, "Malgun Gothic", false));
            Section("최근 사용", p.Recent);
            if (query != "" || seen.Count == 0) Section("설치된 글꼴", installed.Select(f => f.Name));
            var previous = (box.SelectedItem as FontRow)?.Name;
            box.ItemsSource = rows;
            if (previous != null) box.SelectedItem = rows.FirstOrDefault(r => r.Available && r.Name == previous);
        }
        input.TextChanged += (_, _) => Render();
        refreshFonts = Render;
        Render();
    }
}
