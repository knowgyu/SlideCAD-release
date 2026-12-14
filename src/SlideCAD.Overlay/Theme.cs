using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SlideCAD.Core;

namespace SlideCAD.Overlay;

internal static class Theme
{
    static Theme()
    {
        foreach (var brush in new[] { HintText, Accent, Ink, BorderInk, Divider, Dots, TextInk, HandleFill, HandleHover, Hover, Press })
            brush.Freeze();
    }

    internal static readonly Brush HintText = new SolidColorBrush(Color.FromRgb(138,143,152));
    internal static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(13,153,255));
    internal const double HintSize = 11, HintGap = 4, Outline = 2;
    internal const double Extension = .75;
    internal static DoubleCollection Dashes => [3,2];
    internal const double Small = 9.5, SmallHeight = 15;
    internal static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(232,70,124));
    internal static readonly Brush ReadOnlyInk = HintText;
    internal static readonly Brush Paper = Brushes.White, Clear = Brushes.Transparent;
    internal static readonly Brush BorderInk = new SolidColorBrush(Color.FromRgb(227,227,227));
    internal static readonly Brush Divider = new SolidColorBrush(Color.FromRgb(238,238,238));
    // The handle is filled with the accent so it stands out on a white slide.
    internal static readonly Brush Dots = Brushes.White;
    internal static readonly Brush HandleFill = new SolidColorBrush(Color.FromRgb(13,153,255));
    internal static readonly Brush TextInk = new SolidColorBrush(Color.FromRgb(34,34,34));
    internal static readonly Brush HandleHover = new SolidColorBrush(Color.FromRgb(0,122,214));
    internal static readonly Brush Hover = new SolidColorBrush(Color.FromRgb(242,242,242));
    internal static readonly Brush Press = new SolidColorBrush(Color.FromRgb(232,232,232));
    internal static Brush Swatch(Rgb c) => new SolidColorBrush(Color.FromRgb(c.R,c.G,c.B));
    internal static readonly FontFamily Face = new("Segoe UI, Malgun Gothic");
    internal const double StrokeWidth = 1, TickHalfLength = 5, LabelFontSize = 11, LabelClearance = 6,
        OutsideOffset = 8, OffsetDistance = 24, ExtensionGap = 6, ExtensionOvershoot = 6, BesideGap = 6;
    internal const double Badge = 18, Pad = 5, Radius = 4, PanelRadius = 10, HandleRadius = 8, CellRadius = 6;
    internal const double HandleWidth = 36, HandleHeight = 28, Gap = 8, Clearance = 22, Reserve = 16,
        LabelMargin = 3, CursorClearance = 22, Dot = 4, DotMargin = 2, BarHeight = 32, Body = 12, FocusStroke = 1.5;
    // Retain the existing input/list capacity and pane constraints.
    internal const double EditorWidth = 92, EditorHeight = 26, NoticeWidth = 148, EditorWithNoticeHeight = 48,
        ListWidth = 270, ListHeight = 380, FontRows = 285, PreviewWidth = 95, SizeWidth = 56;
    internal static Thickness Pixel(double scale) => new(1/scale);
    internal const int ClampTime = 2000;
    internal const int Fade = 400;

    internal static ControlTemplate Template(Type type)
    {
        bool input = type == typeof(TextBox);
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(input ? Radius : CellRadius));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        if (input)
        {
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(FocusStroke));
        }
        var child = new FrameworkElementFactory(input ? typeof(ScrollViewer) : typeof(ContentPresenter));
        if (input) child.Name = "PART_ContentHost";
        child.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        if (type == typeof(Button)) child.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.AppendChild(child);
        var template = new ControlTemplate(type) { VisualTree = border };
        if (!input)
        {
            template.Triggers.Add(new Trigger { Property = UIElement.IsMouseOverProperty, Value = true,
                Setters = { new Setter(Control.BackgroundProperty, Hover) } });
            template.Triggers.Add(new Trigger { Property = type == typeof(Button) ? Button.IsPressedProperty : ListBoxItem.IsSelectedProperty,
                Value = true, Setters = { new Setter(Control.BackgroundProperty, Press) } });
        }
        return template;
    }

    internal static void StyleWindow(Window window)
    {
        foreach (var type in new[] { typeof(Button), typeof(TextBox) })
        {
            var style = new Style(type);
            style.Setters.Add(new Setter(Control.TemplateProperty, Template(type)));
            style.Setters.Add(new Setter(Control.ForegroundProperty, TextInk));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Paper));
            // Only the box being typed in shows the accent; the others keep the panel border.
            style.Setters.Add(new Setter(Control.BorderBrushProperty, type == typeof(TextBox) ? BorderInk : Accent));
            if (type == typeof(TextBox))
                style.Triggers.Add(new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true,
                    Setters = { new Setter(Control.BorderBrushProperty, Accent) } });
            window.Resources[type] = style;
        }
    }
}
