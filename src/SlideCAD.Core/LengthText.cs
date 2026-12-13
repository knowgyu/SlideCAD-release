using System.Globalization;
using System.Text.RegularExpressions;

namespace SlideCAD.Core;

// The unit system Windows is set to. PowerPoint shows cm or inches from this setting alone.
public enum MeasureSystem { Metric, US }

// A distance in points, the unit PowerPoint stores. Conversion happens only at display and input.
public readonly record struct Length(double Pt);

public static partial class LengthText
{
    public static string Filter(string text, bool hasPoint = false)
    {
        var result = new System.Text.StringBuilder();
        foreach (char c in text)
        {
            if (char.IsAsciiDigit(c)) result.Append(c);
            else if (!hasPoint && c is '.' or ',')
            {
                result.Append('.');
                hasPoint = true;
            }
        }
        return result.ToString();
    }

    const double PointsPerInch = 72;
    const double PointsPerCm = 72 / 2.54;
    const double PointsPerMm = 72 / 25.4;

    // "1.20 cm" or "0.47\"": two decimals, like PowerPoint's Size and Position boxes.
    public static string Format(Length length, MeasureSystem system)
    {
        bool metric = system == MeasureSystem.Metric;
        double value = length.Pt / (metric ? PointsPerCm : PointsPerInch);
        return value.ToString("F2", CultureInfo.InvariantCulture) + (metric ? " cm" : "\"");
    }

    // A plain non-negative number with an optional unit. A bare number is in the display unit.
    [GeneratedRegex(@"^(?<number>[0-9]*\.?[0-9]+)\s*(?<unit>cm|mm|in|""|pt)?$", RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InputPattern();

    // Returns null for anything that is not a plain length: empty, negative, arithmetic, unknown units.
    public static Length? Parse(string text, MeasureSystem system)
    {
        var match = InputPattern().Match(text.Trim());
        if (!match.Success) return null;
        if (!double.TryParse(match.Groups["number"].Value, CultureInfo.InvariantCulture, out var number)) return null;

        double pointsPerUnit = match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "pt" => 1,
            "mm" => PointsPerMm,
            "cm" => PointsPerCm,
            "in" or "\"" => PointsPerInch,
            _ => system == MeasureSystem.Metric ? PointsPerCm : PointsPerInch,
        };
        double points = number * pointsPerUnit;
        // PowerPoint stores positions as float.
        return points <= float.MaxValue ? new Length(points) : null;
    }
}
