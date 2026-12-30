using System.Windows.Media;
using Aquila.Helpers;
using Aquila.Models;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// A paint — a colour or a gradient, written as CSS — read, written back and drawn (docs/cores-e-formas, phase 1).
/// A preset is something somebody else may have written, so the reader is tried against anything at all.
/// </summary>
public sealed class PaintProperties
{
    /// <summary>Any text gives a paint or none, and any text at any opacity gives a frozen brush: a hand-edited preset
    /// must not be able to take the desktop down.</summary>
    [Property(MaxTest = 1000)]
    public bool Anything_reads_or_is_refused_and_always_draws(string? text, double opacity)
    {
        _ = Paint.Read(text);
        return PaintBrush.From(text, opacity).IsFrozen && PaintBrush.First(text, opacity).IsFrozen;
    }

    private static Gen<double> Opacity => Gen.Choose(0, 1000).Select(i => i / 1000d);

    /// <summary>Every colour a preset held before draws exactly as HexBrush drew it, opacity and all — written in capitals
    /// as the editor writes it, or in small letters as a hand might.</summary>
    [Property(MaxTest = 500)]
    public Property A_plain_colour_draws_as_it_did() =>
        Prop.ForAll(Gen.Choose(0, 0xFFFFFF).ToArbitrary(), Opacity.ToArbitrary(), Gen.Elements(true, false).ToArbitrary(),
            (rgb, opacity, capitals) =>
            {
                var hex = capitals ? $"#{rgb:X6}" : $"#{rgb:x6}";
                return PaintBrush.From(hex, opacity) is SolidColorBrush now
                    && now.Color == HexBrush.From(hex, opacity).Color;
            });

    private static Gen<Rgba> Colours =>
        from r in Gen.Choose(0, 255)
        from g in Gen.Choose(0, 255)
        from b in Gen.Choose(0, 255)
        from a in Gen.Elements(255, 255, 0, 128, 51)
        select new Rgba((byte)r, (byte)g, (byte)b, (byte)a);

    /// <summary>Paints as the editor makes them: solid, or two to six stops in order at whole percents.</summary>
    private static Gen<Paint> Paints =>
        from kind in Gen.Elements(PaintKind.Solid, PaintKind.Linear, PaintKind.Radial)
        from angle in Gen.Choose(0, 359)
        from count in Gen.Choose(2, 6)
        from colours in Colours.ArrayOf(count)
        from places in Gen.Choose(0, 100).ArrayOf(count)
        select kind == PaintKind.Solid
            ? Paint.Solid(colours[0])
            : new Paint(kind, angle, [.. colours.Zip(places.Order(), (c, p) => new PaintStop(c, p / 100d))]);

    /// <summary>What is written reads back as itself: saving a preset twice writes the same file.</summary>
    [Property(MaxTest = 500)]
    public Property What_is_written_reads_back_the_same() =>
        Prop.ForAll(Paints.ToArbitrary(), paint => Paint.Read(paint.Write())?.Write() == paint.Write());

    /// <summary>Gradients written by hand, every stop with a place or without one, anywhere from below the start to past
    /// the end: the stops come out within the gradient and never one before the one ahead of it — where CSS puts them.</summary>
    [Property(MaxTest = 500)]
    public Property Stops_land_in_order_inside_the_gradient() =>
        Prop.ForAll(
            (from count in Gen.Choose(2, 6)
             from stops in (from colour in Colours
                            from place in Gen.OneOf(Gen.Constant(""), Gen.Choose(-50, 150).Select(p => $" {p}%"))
                            select colour.Hex + place).ArrayOf(count)
             select stops).ToArbitrary(),
            stops =>
            {
                var paint = Paint.Read($"linear-gradient(45deg, {string.Join(", ", stops)})");
                var at = paint!.Stops.Select(s => s.Offset).ToList();
                return at.All(o => o is >= 0 and <= 1) && at.Zip(at.Skip(1), (a, b) => a <= b).All(x => x);
            });

    [Theory]
    [InlineData("#C8E632", 0xC8, 0xE6, 0x32, 255)]
    [InlineData("#c8e632", 0xC8, 0xE6, 0x32, 255)]
    [InlineData("#C8E63280", 0xC8, 0xE6, 0x32, 0x80)]   // CSS's order: alpha last
    [InlineData("#FFF", 255, 255, 255, 255)]
    [InlineData("rgba(200, 230, 50, 0.5)", 200, 230, 50, 128)]
    [InlineData("rgb(200 230 50 / 50%)", 200, 230, 50, 128)]
    [InlineData("rgb(100%, 0%, 0%)", 255, 0, 0, 255)]
    public void A_colour_reads_as_CSS_means_it(string text, int r, int g, int b, int a)
    {
        var paint = Paint.Read(text);
        Assert.Equal(PaintKind.Solid, paint!.Kind);
        Assert.Equal(new Rgba((byte)r, (byte)g, (byte)b, (byte)a), paint.Stops[0].Colour);
    }

    [Theory]
    [InlineData("linear-gradient(90deg, #1E1E1E, #C8E632)", PaintKind.Linear, 90.0, "0,1")]
    [InlineData("linear-gradient(to right, #1E1E1E, #C8E632)", PaintKind.Linear, 90.0, "0,1")]
    [InlineData("linear-gradient(0.25turn, #000, #FFF)", PaintKind.Linear, 90.0, "0,1")]
    [InlineData("linear-gradient(-90deg, #000, #FFF)", PaintKind.Linear, 270.0, "0,1")]
    [InlineData("linear-gradient(#000, #FFF)", PaintKind.Linear, 180.0, "0,1")]
    [InlineData("linear-gradient(#000, #111 30%, #222, #333 90%, #444)", PaintKind.Linear, 180.0, "0,0.3,0.6,0.9,1")]
    [InlineData("linear-gradient(#000 50%, #FFF 20%)", PaintKind.Linear, 180.0, "0.5,0.5")]
    [InlineData("linear-gradient(90deg, rgba(0, 0, 0, 0.5) 10%, #FFF)", PaintKind.Linear, 90.0, "0.1,1")]
    [InlineData("radial-gradient(#FFF, #000)", PaintKind.Radial, 180.0, "0,1")]
    [InlineData("radial-gradient(circle at center, #FFF, #000)", PaintKind.Radial, 180.0, "0,1")]
    public void A_gradient_reads_as_CSS_means_it(string text, PaintKind kind, double angle, string places)
    {
        var paint = Paint.Read(text);
        Assert.Equal(kind, paint!.Kind);
        Assert.Equal(angle, paint.Angle, 6);
        Assert.Equal(places, string.Join(",", paint.Stops.Select(s => Math.Round(s.Offset, 6).ToString(System.Globalization.CultureInfo.InvariantCulture))));
    }

    /// <summary>Not paints: the reader says so rather than guess, and the brush is HexBrush's — transparent, or a name
    /// WPF knows.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("linear-gradient(#000)")]
    [InlineData("linear-gradient(90deg, red, blue)")]
    [InlineData("linear-gradient(90deg, #000, #FFF")]
    [InlineData("radial-gradient(circle at 50% 50%, #FFF, #000)")]
    [InlineData("Red")]
    public void What_is_not_a_paint_is_refused(string text) => Assert.Null(Paint.Read(text));

    [Fact]
    public void A_name_WPF_knows_still_draws() =>
        Assert.Equal(Colors.Red, ((SolidColorBrush)PaintBrush.From("Red")).Color);

    /// <summary>CSS's directions in WPF's terms: 90 runs left to right across the middle, 180 top to bottom.</summary>
    [Theory]
    [InlineData(90.0, 0.0, 0.5, 1.0, 0.5)]
    [InlineData(180.0, 0.5, 0.0, 0.5, 1.0)]
    [InlineData(270.0, 1.0, 0.5, 0.0, 0.5)]
    [InlineData(45.0, 0.0, 1.0, 1.0, 0.0)]
    public void An_angle_runs_where_CSS_runs_it(double angle, double x0, double y0, double x1, double y1)
    {
        var brush = (LinearGradientBrush)PaintBrush.From($"linear-gradient({angle}deg, #000, #FFF)");
        Assert.Equal(x0, brush.StartPoint.X, 6);
        Assert.Equal(y0, brush.StartPoint.Y, 6);
        Assert.Equal(x1, brush.EndPoint.X, 6);
        Assert.Equal(y1, brush.EndPoint.Y, 6);
    }

    /// <summary>The opacity beside a paint multiplies each stop's own.</summary>
    [Fact]
    public void Opacity_multiplies_every_stop()
    {
        var brush = (LinearGradientBrush)PaintBrush.From("linear-gradient(90deg, #000000, #FFFFFF33)", 0.5);
        Assert.Equal(127, brush.GradientStops[0].Color.A);   // 255 × ½
        Assert.Equal(25, brush.GradientStops[1].Color.A);    // 51 × ½
    }
}
