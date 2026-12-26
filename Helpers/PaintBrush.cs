using System.Windows;
using System.Windows.Media;
using Aquila.Models;

namespace Aquila.Helpers;

/// <summary>
/// A stored paint (<see cref="Paint"/>) as a WPF brush, for the parts of a panel: its background and outline, the
/// title's colour and box, the colour of a reading nothing judges, a dial's track. WPF draws any brush in any of
/// those places, which is why a gradient outline needed nothing but this.
///
/// Frozen and transparent on bad input, as <see cref="HexBrush"/> is. What is not a paint goes to HexBrush, so a
/// colour WPF read before and CSS does not — a name, "Red" — draws as it did.
///
/// The opacity a preset keeps beside a colour multiplies the paint's own, stop by stop: an outline at 25% over a
/// gradient that already fades is the fade at a quarter. For a plain <c>#RRGGBB</c> that is exactly what HexBrush
/// did, so every preset written before draws the same.
/// </summary>
public static class PaintBrush
{
    // An ellipse through the box's corners, as CSS's default radial gradient is: half the box, times √2.
    private const double Corner = 0.7071;

    public static Brush From(string? text, double opacity = 1)
    {
        if (Paint.Read(text) is not { } paint) return HexBrush.From(text, opacity);

        Brush brush = paint.Kind switch
        {
            PaintKind.Solid => new SolidColorBrush(Colour(paint.Stops[0].Colour, opacity)),
            PaintKind.Linear => Linear(paint, opacity),
            _ => new RadialGradientBrush(Stops(paint, opacity)) { RadiusX = Corner, RadiusY = Corner },
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>The paint's first colour, where only one will do: the halo a chart keeps round its numbers, the lines
    /// that mark its limits.</summary>
    public static Brush First(string? text, double opacity = 1)
    {
        if (Paint.Read(text) is not { } paint) return HexBrush.From(text, opacity);

        var brush = new SolidColorBrush(Colour(paint.Stops[0].Colour, opacity));
        brush.Freeze();
        return brush;
    }

    /// <summary>The brush laid once over <paramref name="box"/> rather than over each shape it fills: a gradient runs
    /// across a whole drawing instead of starting again in every letter of a logo. A plain colour is itself.</summary>
    public static Brush Across(Brush brush, Rect box)
    {
        Point At(Point p) => new(box.X + p.X * box.Width, box.Y + p.Y * box.Height);

        GradientBrush? laid = brush switch
        {
            LinearGradientBrush linear => new LinearGradientBrush(linear.GradientStops, At(linear.StartPoint),
                At(linear.EndPoint)),
            RadialGradientBrush radial => new RadialGradientBrush(radial.GradientStops)
            {
                Center = At(radial.Center),
                GradientOrigin = At(radial.GradientOrigin),
                RadiusX = radial.RadiusX * box.Width,
                RadiusY = radial.RadiusY * box.Height,
            },
            _ => null,
        };
        if (laid is null) return brush;

        laid.MappingMode = BrushMappingMode.Absolute;
        laid.Freeze();
        return laid;
    }

    /// <summary>
    /// CSS's angle in the box: the gradient runs through the middle, and long enough that its ends reach the corners —
    /// half of |sin| + |cos| each way, in a box a unit wide. The box is the one the brush fills, stretched, so a
    /// diagonal in a wide box lies flatter than CSS draws it; straight angles are exact.
    /// </summary>
    private static LinearGradientBrush Linear(Paint paint, double opacity)
    {
        var radians = paint.Angle * Math.PI / 180;
        var (x, y) = (Math.Sin(radians), -Math.Cos(radians));
        var half = (Math.Abs(x) + Math.Abs(y)) / 2;

        return new LinearGradientBrush(Stops(paint, opacity),
            new Point(0.5 - x * half, 0.5 - y * half), new Point(0.5 + x * half, 0.5 + y * half));
    }

    private static GradientStopCollection Stops(Paint paint, double opacity) =>
        new(paint.Stops.Select(s => new GradientStop(Colour(s.Colour, opacity), s.Offset)));

    // Written as HexBrush writes its alpha, so a plain colour comes out to the same byte.
    private static Color Colour(Rgba c, double opacity) =>
        Color.FromArgb((byte)Math.Clamp(c.A / 255.0 * opacity * 255, 0, 255), c.R, c.G, c.B);
}
