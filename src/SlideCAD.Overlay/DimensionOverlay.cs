using static SlideCAD.Overlay.Theme;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SlideCAD.Core;

namespace SlideCAD.Overlay;

// Everything needed to draw one selection: the slide pane rectangle in physical pixels, where
// slide point (0, 0) lands on screen and how many pixels one point is, the selection and its
// dimensions, and the scene stamp.
public record OverlayModel(
    nint Owner,
    int PaneLeft, int PaneTop, int PaneWidth, int PaneHeight,
    double SlideX, double SlideY, double ScaleX, double ScaleY,
    IReadOnlyList<ShapeBox> Selection, IReadOnlyList<Dimension> Dimensions, MeasureSystem Units, long Stamp, Rect Handle = default);

// FR-10, FR-12, FR-13, FR-18: dimension lines on a click-through layer over the slide pane, and one
// small window per number so the number alone can take a double click (FR-20).
public sealed partial class DimensionOverlay
{
    Surface? layer;                     // name read by the capture test
    OverlayModel? current;
    readonly List<Surface?> numbers = [];
    readonly List<Rect> bounds = [];

    public IEnumerable<Rect> Labels => bounds;

    public void Hide()
    {
        ResetEditing();
        foreach (var number in numbers) number?.Close();
        numbers.Clear();
        bounds.Clear();
        layer?.Close();
        layer = null;
        current = null;
    }

    public void Show(OverlayModel model)
    {
        if (current?.Owner != model.Owner) Hide();
        current = model;
        // While a number is being edited the drawing stays as it was; it is redrawn after.
        if (editing != null) return;

        layer ??= new Surface(model.Owner, clickThrough: true);
        layer.Place(model.PaneLeft, model.PaneTop, model.PaneWidth, model.PaneHeight);
        var canvas = new Canvas { ClipToBounds = true };
        layer.Content = canvas;
        double dpi = layer.Scale;

        void Stroke(Point from, Point to, Brush ink, double thickness = StrokeWidth) =>
            canvas.Children.Add(new Line { Stroke = ink, StrokeThickness = thickness, X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y });

        var dimensions = model.Dimensions;
        while (numbers.Count > dimensions.Count)
        {
            numbers[^1]?.Close();
            numbers.RemoveAt(numbers.Count - 1);
        }

        bounds.Clear();
        var badges = new Border[dimensions.Count];
        var labels = new SlideCAD.Core.Label[dimensions.Count];
        var centres = new Point[dimensions.Count];
        for (int i = 0; i < dimensions.Count; i++)
        {
            var dimension = dimensions[i];
            bool horizontal = dimension.Horizontal;
            var ink = dimension.Editable ? Ink : ReadOnlyInk;
            // One WPF unit across the line, toward where it is offset.
            var across = horizontal ? new Vector(0, 1) : new Vector(1, 0);
            var offset = across * dimension.Offset * OffsetDistance;

            var onShapeStart = ToLayer(model, horizontal, dimension.Start, dimension.Cross, dpi);
            var onShapeEnd = ToLayer(model, horizontal, dimension.End, dimension.Cross, dpi);
            var start = onShapeStart + offset;
            var end = onShapeEnd + offset;
            if (dimension.Measure == Measure.Offset)
            {
                // Cross is the neighbour's edge; on it the bar hides under the shape border.
                // Step into the neighbour, away from the guide's origin.
                var inward = across * Math.Sign(dimension.Cross - dimension.Guide) * ExtensionGap;
                start += inward;
                end += inward;
                var at = dimension.Edge == 1 ? end : start;
                var guide = ToLayer(model, horizontal, dimension.Edge == 1 ? dimension.End : dimension.Start, dimension.Guide, dpi);
                canvas.Children.Add(new Line { X1=guide.X, Y1=guide.Y, X2=at.X, Y2=at.Y,
                    Stroke=Theme.HintText, StrokeThickness=Theme.Extension, StrokeDashArray=Theme.Dashes });
                Stroke(start,end,Theme.HintText,FocusStroke);
                start = end = at;
            }
            else if (dimension.DrawLine)
            {
                Stroke(start, end, ink);
                var tick = across * TickHalfLength;
                Stroke(start - tick, start + tick, ink);
                Stroke(end - tick, end + tick, ink);
                if (dimension.Offset != 0)
                {
                    var outward = across * dimension.Offset;
                    Stroke(onShapeStart + outward * ExtensionGap, start + outward * ExtensionOvershoot, ink, Extension);
                    Stroke(onShapeEnd + outward * ExtensionGap, end + outward * ExtensionOvershoot, ink, Extension);
                }
            }

            if (numbers.Count == i) numbers.Add(null);
            if (dimension.Editable && numbers[i] == null)
            {
                var created = new Surface(model.Owner, clickThrough: false);
                numbers[i] = created;
                WireEditing(created, i);
            }
            if (!dimension.Editable && numbers[i] != null)
            {
                numbers[i]?.Close();
                numbers[i] = null;
            }
            centres[i] = start + (end-start)/2;
            labels[i] = MeasureNumber(out badges[i], model, dimension, start, end, dpi);
        }
        LabelRect ToSlide(Rect r) => new((r.X-model.SlideX)/model.ScaleX,(r.Y-model.SlideY)/model.ScaleY,
            r.Width/model.ScaleX,r.Height/model.ScaleY);
        var obstacles = model.Selection.Where(b => b.Kind is not (ShapeKind.Line or ShapeKind.RisingLine))
            .Select(b => new LabelRect(b.Left,b.Top,b.Width,b.Height)).ToArray();
        var layout = LabelLayout.Arrange(labels, model.Handle.IsEmpty ? default : ToSlide(model.Handle), obstacles,
            ToSlide(new(model.PaneLeft,model.PaneTop,model.PaneWidth,model.PaneHeight)));
        for (int i = 0; i < layout.Length; i++)
        {
            var (placement,r) = layout[i];
            var window = numbers[i];
            if (placement == Placement.Hidden) { window?.Hide(); continue; }
            if (placement == Placement.Small) Shrink(badges[i]);
            int x = (int)Math.Round(model.SlideX + r.X*model.ScaleX);
            int y = (int)Math.Round(model.SlideY + r.Y*model.ScaleY);
            int w = (int)Math.Round(r.Width*model.ScaleX), h = (int)Math.Round(r.Height*model.ScaleY);
            if (x < model.PaneLeft || y < model.PaneTop || x+w > model.PaneLeft+model.PaneWidth || y+h > model.PaneTop+model.PaneHeight)
            {
                window?.Hide();
                continue;
            }
            if (placement != Placement.Inline || dimensions[i].Measure == Measure.Gap && dimensions[i].Outside(r.Width))
                Stroke(centres[i],new((x+w/2d-model.PaneLeft)/dpi,(y+h/2d-model.PaneTop)/dpi),
                    dimensions[i].Editable ? Ink : ReadOnlyInk);
            bounds.Add(new(x,y,w,h));
            if (window == null)
            {
                Canvas.SetLeft(badges[i],(x-model.PaneLeft)/dpi);
                Canvas.SetTop(badges[i],(y-model.PaneTop)/dpi);
                canvas.Children.Add(badges[i]);
            }
            else
            {
                window.Content = badges[i];
                window.Cursor = System.Windows.Input.Cursors.IBeam;
                window.Place(x,y,w,h);
            }
        }
    }

    // FR-108. No COM. Replacing the scene discards this canvas immediately.
    internal void Highlight(OverlayModel model, ShapeChange[] changes)
    {
        if (layer?.Content is not Canvas canvas || current == null ||
            !model.Selection.Select(b => b.Key).SequenceEqual(current.Selection.Select(b => b.Key))) return;
        foreach (var change in changes)
        {
            var box = model.Selection.First(b => b.Key == change.Key);
            var start = ToLayer(model, true, change.Left ?? box.Left, change.Top ?? box.Top, layer.Scale);
            var outline = new Rectangle
            {
                Width = (change.Width ?? box.Width)*model.ScaleX/layer.Scale,
                Height = (change.Height ?? box.Height)*model.ScaleY/layer.Scale,
                Stroke = Theme.Accent, StrokeThickness = Theme.Outline
            };
            Canvas.SetLeft(outline, start.X);
            Canvas.SetTop(outline, start.Y);
            canvas.Children.Add(outline);
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(Theme.Fade));
            fade.Completed += (_, _) => canvas.Children.Remove(outline);
            outline.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }

    // Slide point (along the line's axis, across it) to WPF units inside the layer.
    static Point ToLayer(OverlayModel model, bool horizontal, double along, double across, double dpi)
    {
        double u = horizontal ? along : across;
        double v = horizontal ? across : along;
        return new Point(
            (model.SlideX - model.PaneLeft + u * model.ScaleX) / dpi,
            (model.SlideY - model.PaneTop + v * model.ScaleY) / dpi);
    }

    static void Shrink(Border label)
    {
        ((TextBlock)label.Child).FontSize = Theme.Small;
        label.Height = Theme.SmallHeight;
    }

    static SlideCAD.Core.Label MeasureNumber(out Border label, OverlayModel model, Dimension dimension, Point start, Point end, double dpi)
    {
        bool horizontal = dimension.Horizontal;
        var ink = dimension.Editable ? Ink : ReadOnlyInk;
        label = new Border
        {
            Height = Badge,
            BorderThickness = dimension.Editable ? default : Pixel(dpi),
            BorderBrush = ink,
            Background = dimension.Editable ? Ink : Paper,
            CornerRadius = new CornerRadius(Radius),
            Padding = new Thickness(Pad, 0, Pad, 0),
            Child = new TextBlock
            {
                Text = dimension.Text(model.Units),
                FontSize = LabelFontSize,
                Foreground = dimension.Editable ? Paper : ink,
                FontFamily = Face,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        System.Windows.Documents.Typography.SetNumeralAlignment((TextBlock)label.Child, FontNumeralAlignment.Tabular);
        // Measured off-screen, so match the Display mode the number window draws with (Surface).
        // Ideal measuring is narrower and the window then clips the unit.
        TextOptions.SetTextFormattingMode(label, TextFormattingMode.Display);
        if (dimension.Measure == Measure.Offset)
        {
            label.Background = null;
            label.BorderBrush = null;
            var text = (TextBlock)label.Child;
            text.Foreground = Theme.HintText;
            text.FontSize = Theme.HintSize;
        }
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = label.DesiredSize;

        // Label length in slide points, to decide whether it fits inside the line.
        double labelSpan = horizontal
            ? (size.Width + LabelClearance) * dpi / model.ScaleX
            : (size.Height + LabelClearance) * dpi / model.ScaleY;
        var centre = start + (end - start) / 2;
        // A number with no line of its own (a line's length) goes to the side its shape does not
        // cross, its nearest corner a small gap from the point.
        if (dimension.Beside is (int bx, int by) && (bx, by) != default)
        {
            if (dimension.Measure == Measure.Angle)
                centre += new Vector(bx*size.Width/2,size.Height);
            centre += new Vector(bx * (size.Width / 2 + BesideGap), by * (size.Height / 2 + BesideGap));
        }
        // A number too long for its line, or a zero distance, moves beside it: away from the shape
        // for offset dimensions, above or left otherwise. A zero gap keeps its number on the edge.
        else if (!dimension.DrawLine && dimension.Measure != Measure.Gap || dimension.Outside(labelSpan))
        {
            int side = dimension.Offset == 0 ? -1 : dimension.Offset;
            double clearance = horizontal ? size.Height / 2 + OutsideOffset : size.Width / 2 + OutsideOffset;
            centre += (horizontal ? new Vector(0, 1) : new Vector(1, 0)) * side * clearance;
        }

        LabelRect RectAt(Point point, Size measured) => new(
            (model.PaneLeft + Math.Round((point.X-measured.Width/2)*dpi)-model.SlideX)/model.ScaleX,
            (model.PaneTop + Math.Round((point.Y-measured.Height/2)*dpi)-model.SlideY)/model.ScaleY,
            Math.Ceiling(measured.Width*dpi)/model.ScaleX, Math.Ceiling(measured.Height*dpi)/model.ScaleY);
        var away = horizontal ? new Vector(0,1) : new Vector(1,0);
        var outside = centre + away * (dimension.Offset == 0 ? -1 : dimension.Offset)
            * ((horizontal ? size.Height : size.Width)+OutsideOffset);
        if (!horizontal && dimension.Offset != 0 && size.Width/2 + ExtensionGap >= OffsetDistance)
            centre.X += dimension.Offset * ExtensionGap;
        var original = RectAt(centre,size);
        var moved = RectAt(outside,size);
        Shrink(label);
        label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var small = RectAt(outside,label.DesiredSize);
        label.Height = Badge;
        ((TextBlock)label.Child).FontSize = dimension.Measure == Measure.Offset ? Theme.HintSize : LabelFontSize;
        return new(dimension.Measure,dimension.Editable,original,moved,small);
    }
}
