using System.Windows;
using System.Windows.Media;
using Aquila.Controls.Primitives;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace Aquila.Tests;

/// <summary>
/// The glow round a panel (<see cref="Draw.Glow"/>). Its pieces lie side by side: one over another would leave a bright
/// line, room between two a dark one, and a piece over the panel would show through it — and be drawn at every reading.
/// </summary>
public sealed class GlowProperties
{
    private const double Pixel = 1;

    private static readonly Brush Gradient = Frozen(new LinearGradientBrush(Colors.Lime, Colors.Green, 90));

    private static Arbitrary<(Rect Panel, double Radius, double Reach, Brush Paint)> Glows() =>
        (from at in Gen.Choose(-1000, 1000)
         from width in Gen.Choose(1, 2000)
         from height in Gen.Choose(1, 2000)
         from radius in Gen.Choose(0, 400)
         from reach in Gen.Choose(1, 400)
         from paint in Gen.Elements(Brushes.Lime, Gradient)
         select (new Rect(at / 7d, at / 9d, 2 + width / 3d, 2 + height / 3d), radius / 3d, reach / 4d, paint)).ToArbitrary();

    [Property(MaxTest = 500)]
    public Property The_pieces_lie_side_by_side_round_the_panel() =>
        Prop.ForAll(Glows(), glow =>
        {
            var (panel, radius, reach, paint) = glow;
            var drawn = new DrawingGroup();
            using (var drawing = drawn.Open()) Draw.Glow(drawing, panel, radius, reach, paint, Pixel);
            var pieces = Places(drawn).ToList();

            // Everything from a pixel inside the panel's edge to the end of the glow, and the squares the corners round.
            var outside = Rect.Inflate(panel, reach, reach);
            var corner = Math.Max(0, Math.Min(radius, Math.Min(panel.Width, panel.Height) / 2) - Pixel);
            var room = Area(outside) - Area(Rect.Inflate(panel, -Pixel, -Pixel)) + 4 * corner * corner;

            var apart = pieces.SelectMany((a, i) => pieces.Skip(i + 1).Select(b => Rect.Intersect(a, b)))
                .All(shared => shared.IsEmpty || Area(shared) < 1e-6);
            return apart
                && pieces.All(piece => Rect.Inflate(outside, 1e-6, 1e-6).Contains(piece))
                && Math.Abs(pieces.Sum(Area) - room) < 1e-6 * Area(outside);
        });

    private static IEnumerable<Rect> Places(DrawingGroup group) => group.Children.SelectMany(child =>
        child is DrawingGroup inner ? Places(inner) : [child.Bounds]);

    private static double Area(Rect rect) => rect.IsEmpty ? 0 : rect.Width * rect.Height;

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
