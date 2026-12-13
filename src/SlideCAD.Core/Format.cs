namespace SlideCAD.Core;

public record FormatNow(Rgb? Text = null, Rgb? Fill = null, Rgb? Line = null, string? Font = null, double? Size = null)
{
    public Rgb? For(ColorTarget target) => target switch { ColorTarget.Text => Text, ColorTarget.Fill => Fill, _ => Line };
}
public abstract record FormatChange;
public record FontChange(string Name, bool AlsoFarEast) : FormatChange;
public record SizeChange(double? Points, int Step = 0) : FormatChange;
public record ColorChange(ColorTarget Target, Rgb? Color) : FormatChange;
