namespace SlideCAD.Core;

public enum Placement { Inline, Outside, Small, Hidden }

public readonly record struct LabelRect(double X, double Y, double Width, double Height)
{
    public bool Hits(LabelRect r) => r.Width > 0 && r.Height > 0 &&
        X < r.X+r.Width && r.X < X+Width && Y < r.Y+r.Height && r.Y < Y+Height;
}

public record Label(Measure Kind, bool Editable, LabelRect Inline, LabelRect Outside, LabelRect Small);
public record Positioned(Placement Placement, LabelRect Bounds);

public static class LabelLayout
{
    public static Positioned[] Arrange(Label[] labels, LabelRect handle, LabelRect[]? shapes = null, LabelRect? pane = null)
    {
        var result = new Positioned[labels.Length];
        var used = new List<LabelRect>(shapes ?? []) { handle };
        bool Fits(LabelRect r) => (pane is not { } p || r.X >= p.X && r.Y >= p.Y &&
            r.X+r.Width <= p.X+p.Width && r.Y+r.Height <= p.Y+p.Height) && !used.Any(r.Hits);

        foreach (int i in Enumerable.Range(0,labels.Length).OrderByDescending(i => labels[i].Editable)
            .ThenBy(i => labels[i].Kind).ThenBy(i => i))
        {
            var l = labels[i];
            var placed = Fits(l.Inline) ? new Positioned(Placement.Inline,l.Inline)
                : Fits(l.Outside) ? new Positioned(Placement.Outside,l.Outside)
                : Fits(l.Small) ? new Positioned(Placement.Small,l.Small)
                : l.Editable ? Extend(l.Small) : new Positioned(Placement.Hidden,default);
            result[i] = placed;
            if (placed.Placement != Placement.Hidden) used.Add(placed.Bounds);
        }
        return result;

        Positioned Extend(LabelRect r)
        {
            if (pane is { } bounds && r.Width <= bounds.Width && r.Height <= bounds.Height)
            {
                r = r with
                {
                    X = Math.Clamp(r.X,bounds.X,bounds.X+bounds.Width-r.Width),
                    Y = Math.Clamp(r.Y,bounds.Y,bounds.Y+bounds.Height-r.Height)
                };
                if (Fits(r)) return new(Placement.Small,r);
            }
            // Prefer the nearest free vertical lane. Also try horizontal lanes at pane edges.
            for (int n=1; n<=used.Count+2; n++)
                foreach (int sign in new[] {-1,1})
                {
                    var vertical = r with { Y = r.Y + n*sign*r.Height };
                    if (Fits(vertical)) return new(Placement.Small,vertical);
                    var horizontal = r with { X = r.X + n*sign*r.Width };
                    if (Fits(horizontal)) return new(Placement.Small,horizontal);
                }
            return new(Placement.Small,r);
        }
    }
}
