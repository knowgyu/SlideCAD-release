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
    IReadOnlyList<ShapeBox> Selection, IReadOnlyList<Dimension> Dimensions, MeasureSystem Units, long Stamp);

// FR-10, FR-12, FR-13, FR-18: dimension lines on a click-through layer over the slide pane, and one
// small window per number so the number alone can take a double click (FR-20).
public sealed partial class DimensionOverlay
{
    static readonly SolidColorBrush Ink = new(Color.FromRgb(0, 86, 202));
    static readonly SolidColorBrush ReadOnlyInk = new(Color.FromRgb(112, 117, 124));
    const double StrokeWidth = 1.25;
    const double TickHalfLength = 5;
    const double LabelFontSize = 12;
    const double LabelClearance = 6;    // extra room the number needs to sit inside its line
    const double OutsideOffset = 8;     // distance of a number moved beside a short line
    const double OffsetDistance = 14;   // how far a size dimension sits off the shape (FR-18)
    const double ExtensionGap = 2;      // extension lines start this far from the shape...
    const double ExtensionOvershoot = 4; // ...and end this far past the dimension line
    const double BesideGap = 6;         // gap between a line's middle and its length number

    Surface? layer;                     // name read by the capture test
    OverlayModel? current;
    readonly List<Surface> numbers = [];

    public IEnumerable<Rect> Labels => numbers.Where(n => n.IsVisible).Select(n => n.Bounds);

    public void Hide()
    {
        ResetEditing();
        foreach (var number in numbers) number.Close();
        numbers.Clear();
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

        void Stroke(Point from, Point to, Brush ink) =>
            canvas.Children.Add(new Line { Stroke = ink, StrokeThickness = StrokeWidth, X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y });

        var dimensions = model.Dimensions;
        while (numbers.Count > dimensions.Count)
        {
            numbers[^1].Close();
            numbers.RemoveAt(numbers.Count - 1);
        }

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
            if (dimension.DrawLine)
            {
                Stroke(start, end, ink);
                var tick = across * TickHalfLength;
                Stroke(start - tick, start + tick, ink);
                Stroke(end - tick, end + tick, ink);
                if (dimension.Offset != 0)
                {
                    var outward = across * dimension.Offset;
                    Stroke(onShapeStart + outward * ExtensionGap, start + outward * ExtensionOvershoot, ink);
                    Stroke(onShapeEnd + outward * ExtensionGap, end + outward * ExtensionOvershoot, ink);
                }
            }

            if (numbers.Count == i)
            {
                var created = new Surface(model.Owner, clickThrough: false);
                numbers.Add(created);
                WireEditing(created, i);
            }
            PlaceNumber(numbers[i], model, dimension, start, end, dpi);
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

    void PlaceNumber(Surface number, OverlayModel model, Dimension dimension, Point start, Point end, double dpi)
    {
        bool horizontal = dimension.Horizontal;
        var ink = dimension.Editable ? Ink : ReadOnlyInk;
        var label = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = ink,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 1, 4, 1),
            Child = new TextBlock
            {
                Text = dimension.Text(model.Units),
                FontSize = LabelFontSize,
                Foreground = ink,
                FontWeight = FontWeights.SemiBold,
            },
        };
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

        int x = (int)Math.Round((centre.X - size.Width / 2) * dpi);
        int y = (int)Math.Round((centre.Y - size.Height / 2) * dpi);
        int width = (int)Math.Ceiling(size.Width * dpi);
        int height = (int)Math.Ceiling(size.Height * dpi);
        // A number that would stick out of the slide pane is not shown.
        if (x < 0 || y < 0 || x + width > model.PaneWidth || y + height > model.PaneHeight)
        {
            number.Hide();
            return;
        }
        number.Cursor = dimension.Editable ? System.Windows.Input.Cursors.IBeam : System.Windows.Input.Cursors.Arrow;
        number.Content = label;
        number.Place(x + model.PaneLeft, y + model.PaneTop, width, height);
    }
}
