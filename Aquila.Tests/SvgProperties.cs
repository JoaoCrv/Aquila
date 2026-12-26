using System.Windows;
using System.Windows.Media;
using Aquila.Helpers;
using Aquila.Models;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// An SVG read for its geometry (docs/cores-e-formas, phase 2b). A drawing is a file somebody else made — and can
/// arrive in a pack — so the reader is tried against anything at all, and against files written in SVG's own
/// vocabulary, with the junk real files carry.
/// </summary>
public sealed class SvgProperties
{
    /// <summary>Whatever the path data, what comes out is something WPF's path language reads — or nothing.</summary>
    private static bool Draws(string data)
    {
        if (data.Length == 0) return true;
        _ = Geometry.Parse("F1 " + data);
        return true;
    }

    [Property(MaxTest = 1000)]
    public bool Any_text_is_read_or_refused(string? text)
    {
        _ = Svg.Read(text);
        return Draws(Svg.Path(text ?? ""));
    }

    private static readonly string[] Names =
        ["g", "path", "rect", "circle", "ellipse", "line", "polyline", "polygon", "svg", "a", "defs", "text", "use", "style",
         "script", "title"];

    private static readonly string[] AttributeNames =
        ["d", "x", "y", "width", "height", "rx", "ry", "cx", "cy", "r", "x1", "y1", "x2", "y2", "points", "transform", "fill",
         "stroke", "stroke-width", "fill-rule", "stroke-linecap", "stroke-linejoin", "display", "style", "viewBox", "class",
         "id", "opacity", "fill-opacity", "stroke-opacity"];

    private static readonly string[] Values =
        ["0", "10", "-5", "1e3", "1e999", ".5.5", "10px", "50%", "", "inherit", "none", "red", "currentColor", "url(#g)",
         "evenodd", "round", "bevel", "M0 0L10 10Z", "M10-5a1 1 0 0110 10", "m0 0 10 10 20 20z", "L5", "M0 0 L", "M1e2.5.5",
         "M0,0 C1,2,3,4,5,6 S7 8 9 10 Q1 2 3 4 T5 6 H9 V9 h1 v1 z", "translate(10 20) scale(2)", "rotate(45 5 5)",
         "skewX(90)", "matrix(1 0 0 1 0 0)", "scale(1e308) scale(1e308)", "rotate(", "fill:none;stroke:#000", "display:none",
         "0 0 24 24", "1,2 3,4 5,6", "1 2 3", "a", "b", "a b"];

    // What a <style> holds in real files, and what a broken one might.
    private static readonly string[] Rules =
        [".a{fill:none}", "#b{stroke:red;stroke-width:2}", "rect.a{opacity:0}", "g .a{fill:none}", "*{fill-opacity:0}",
         "@media x{.a{stroke:none}}", "/* unclosed", ".a,.b{stroke:#000}", "{}", "}}{{", "a{", ".a.b#c#d{fill:none}",
         "<![CDATA[.b{fill:none}]]>", "path{d:M0 0}", ""];

    private static Gen<string> Element(int depth) =>
        from name in Gen.Elements(Names)
        from picked in Gen.Elements(true, false, false, false).ArrayOf(AttributeNames.Length)
        from values in Gen.Elements(Values).ArrayOf(AttributeNames.Length)
        from count in Gen.Choose(0, depth == 0 ? 0 : 3)
        from children in depth == 0 ? Gen.Constant(Array.Empty<string>()) : Element(depth - 1).ArrayOf(count)
        let attributes = string.Concat(AttributeNames.Where((_, i) => picked[i]).Select((a, i) => $" {a}=\"{values[i]}\""))
        select children.Length == 0 ? $"<{name}{attributes}/>" : $"<{name}{attributes}>{string.Concat(children)}</{name}>";

    private static Gen<string> Files =>
        from frame in Gen.Elements("", " viewBox=\"0 0 24 24\"", " width=\"100\" height=\"50\"", " viewBox=\"0 0 0 0\"")
        from count in Gen.Choose(0, 4)
        from children in Element(3).ArrayOf(count)
        from css in Gen.Elements(Rules).ArrayOf()
        select $"<svg xmlns=\"http://www.w3.org/2000/svg\"{frame}><style>{string.Concat(css)}</style>{string.Concat(children)}</svg>";

    [Property(MaxTest = 500)]
    public bool Any_style_text_is_read(string? css) =>
        Svg.Read($"<svg><style>{System.Security.SecurityElement.Escape(css ?? "")}</style><rect class=\"a\" width=\"1\" height=\"1\"/></svg>")
            is null or { Shapes.Count: <= 1 };

    /// <summary>Every shape read is one WPF can draw, placed by a finite transform with a stroke of no negative width.
    /// </summary>
    [Property(MaxTest = 500)]
    public Property Every_shape_read_can_be_drawn() =>
        Prop.ForAll(Files.ToArbitrary(), file =>
            Svg.Read(file) is not { } drawing
            || drawing.Shapes.All(s => s.Data.Length > 0 && Draws(s.Data) && s.Matrix.IsFinite && s.StrokeWidth >= 0
                && (s.Filled || s.Stroked)));

    /// <summary>Path data written out once is written out the same again: nothing is left to guess the second time.
    /// </summary>
    [Property(MaxTest = 500)]
    public Property Path_data_written_out_reads_back_the_same() =>
        Prop.ForAll(Gen.Elements(Values).ArrayOf().Select(parts => string.Join(" ", parts)).ToArbitrary(), d =>
        {
            var once = Svg.Path(d);
            return Svg.Path(once) == once;
        });

    [Theory]
    [InlineData("M10-5L.5.5", "M 10 -5 L 0.5 0.5")]
    [InlineData("M0 0a1 1 0 012 2", "M 0 0 a 1 1 0 0 1 2 2")]
    [InlineData("M0 0 10 10 20 20", "M 0 0 L 10 10 L 20 20")]
    [InlineData("m0 0 10 10z", "m 0 0 l 10 10 Z")]
    [InlineData("M1e2,0", "M 100 0")]
    [InlineData("M0 0 L 10", "M 0 0")]
    [InlineData("M0 0 Z 5 5", "M 0 0 Z")]
    [InlineData("L 10 10", "")]
    [InlineData("M0 0 X 5 5", "M 0 0")]
    public void Path_data_is_spelt_out(string d, string expected) => Assert.Equal(expected, Svg.Path(d));

    private static SvgShape One(string inside, string root = "") =>
        Assert.Single(Svg.Read($"<svg xmlns=\"http://www.w3.org/2000/svg\"{root}>{inside}</svg>")!.Shapes);

    [Fact]
    public void A_transform_list_places_the_shape_turning_first()
    {
        var shape = One("<g transform=\"translate(10 20)\"><rect width=\"1\" height=\"1\" transform=\"scale(2)\"/></g>");
        Assert.Equal(new SvgMatrix(2, 0, 0, 2, 10, 20), shape.Matrix);
    }

    [Fact]
    public void A_turn_about_a_point_keeps_that_point()
    {
        var m = One("<rect width=\"1\" height=\"1\" transform=\"rotate(90 5 5)\"/>").Matrix;
        Assert.Equal(5, m.A * 5 + m.C * 5 + m.E, 9);
        Assert.Equal(5, m.B * 5 + m.D * 5 + m.F, 9);
        Assert.Equal(5, m.A * 10 + m.C * 5 + m.E, 9);
        Assert.Equal(10, m.B * 10 + m.D * 5 + m.F, 9);
    }

    [Fact]
    public void Style_speaks_over_an_attribute_and_children_inherit()
    {
        var shape = One("<g stroke=\"#000\" stroke-width=\"3\"><path fill=\"red\" style=\"fill: none\" d=\"M0 0L5 5\"/></g>",
            " stroke-linecap=\"round\" stroke-linejoin=\"round\"");
        Assert.False(shape.Filled);
        Assert.True(shape.Stroked);
        Assert.Equal(3, shape.StrokeWidth);
        Assert.Equal(SvgCap.Round, shape.Cap);
        Assert.Equal(SvgJoin.Round, shape.Join);
    }

    [Fact]
    public void A_line_has_no_inside_and_a_fill_rule_is_kept()
    {
        Assert.False(One("<line x2=\"10\" stroke=\"#000\"/>").Filled);
        Assert.True(One("<path fill-rule=\"evenodd\" d=\"M0 0H5V5Z\"/>").EvenOdd);
    }

    [Fact]
    public void A_style_rule_speaks_over_an_attribute_and_under_a_style()
    {
        // Illustrator's way: a class in <defs> says it all.
        var shape = One("<defs><style>.cls-1{fill:none;stroke:#000;stroke-width:2px}</style></defs>"
            + "<path class=\"cls-1\" fill=\"red\" d=\"M0 0H5V5Z\"/>");
        Assert.False(shape.Filled);
        Assert.True(shape.Stroked);
        Assert.Equal(2, shape.StrokeWidth);

        Assert.True(One("<style>.a{fill:none}</style><path class=\"a\" style=\"fill:red\" d=\"M0 0H5V5Z\"/>").Filled);
    }

    [Theory]
    [InlineData("#i{fill:none} .a{fill:red}")]
    [InlineData(".a{fill:red} rect{fill:none} .b.a{fill:none}")]
    [InlineData("rect.a{fill:none} .a{fill:red}")]
    [InlineData(".a{fill:red}/* .a{fill:red} */ .b{fill:red} .a{fill:none}")]
    [InlineData("<![CDATA[ .a, .z { fill: none } ]]>")]
    public void The_weightier_rule_wins_then_the_later(string css) =>
        Assert.False(One($"<style>{css}</style><rect id=\"i\" class=\"a b\" stroke=\"#000\" width=\"5\" height=\"5\"/>").Filled);

    [Theory]
    [InlineData("g .a{fill:none}")]
    [InlineData(".a:hover{fill:none}")]
    [InlineData("[class]{fill:none}")]
    [InlineData(".a.z{fill:none}")]
    [InlineData("#i#j{fill:none}")]
    [InlineData("@media print{fill:none}")]
    public void A_selector_this_does_not_read_matches_nothing(string css) =>
        Assert.True(One($"<style>{css}</style><g><rect id=\"i\" class=\"a\" width=\"5\" height=\"5\"/></g>").Filled);

    [Fact]
    public void A_wholly_transparent_paint_is_not_there()
    {
        Assert.False(One("<path fill-opacity=\"0\" stroke=\"#000\" d=\"M0 0H5V5Z\"/>").Filled);
        Assert.False(One("<g style=\"stroke-opacity:0\"><path stroke=\"#000\" d=\"M0 0H5V5Z\"/></g>").Stroked);
        Assert.True(One("<g fill-opacity=\"0\"><path fill-opacity=\"0.5\" d=\"M0 0H5V5Z\"/></g>").Filled);
    }

    [Theory]
    [InlineData("<defs><path d=\"M0 0H5V5Z\"/></defs>")]
    [InlineData("<g opacity=\"0\"><path d=\"M0 0H5V5Z\"/></g>")]
    [InlineData("<style>.a{fill:none}</style><rect class=\"a\" width=\"5\" height=\"5\"/>")]
    [InlineData("<g display=\"none\"><path d=\"M0 0H5V5Z\"/></g>")]
    [InlineData("<path style=\"display:none\" d=\"M0 0H5V5Z\"/>")]
    [InlineData("<path fill=\"none\" d=\"M0 0H5V5Z\"/>")]
    [InlineData("<rect width=\"0\" height=\"5\"/>")]
    [InlineData("<text>Hello</text><image href=\"http://example.com/x.png\"/>")]
    public void What_draws_nothing_is_left_out(string inside) =>
        Assert.Empty(Svg.Read($"<svg>{inside}</svg>")!.Shapes);

    [Fact]
    public void The_frame_is_the_viewbox_else_the_size_else_none()
    {
        Assert.Equal(new SvgBox(0, 0, 24, 24), Svg.Read("<svg viewBox=\"0,0,24,24\" width=\"9\" height=\"9\"/>")!.Frame);
        Assert.Equal(new SvgBox(0, 0, 100, 50), Svg.Read("<svg width=\"100px\" height=\"50\"/>")!.Frame);
        Assert.Null(Svg.Read("<svg width=\"100%\" height=\"50\"/>")!.Frame);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("<html><svg/></html>")]
    [InlineData("<svg><path d=\"M0 0\"></svg>")]
    // An entity is never expanded: with no DTD read, the reference is an error and the file is refused.
    [InlineData("<!DOCTYPE svg [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;\">]><svg>&b;</svg>")]
    public void What_is_not_an_svg_is_refused(string text) => Assert.Null(Svg.Read(text));

    /// <summary>The DOCTYPE that Illustrator writes names a DTD on the web: it is skipped, never fetched, and the
    /// drawing still reads.</summary>
    [Fact]
    public void A_public_doctype_is_skipped_not_fetched() =>
        Assert.Single(Svg.Read("<?xml version=\"1.0\"?><!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" "
            + "\"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\"><svg><path d=\"M0 0H5V5Z\"/></svg>")!.Shapes);

    /// <summary>A gradient laid over a drawing spans its box once: a plain colour is itself, a gradient's ends land on
    /// the box's own.</summary>
    [Fact]
    public void A_gradient_is_laid_across_the_whole_box()
    {
        var box = new Rect(10, 20, 100, 50);
        var solid = PaintBrush.From("#FF0000");
        Assert.Same(solid, PaintBrush.Across(solid, box));

        var linear = Assert.IsType<LinearGradientBrush>(PaintBrush.Across(PaintBrush.From("linear-gradient(90deg, #000, #fff)"), box));
        Assert.Equal(BrushMappingMode.Absolute, linear.MappingMode);
        Assert.Equal(10, linear.StartPoint.X, 6);
        Assert.Equal(110, linear.EndPoint.X, 6);
        Assert.Equal(45, linear.EndPoint.Y, 6);

        var radial = Assert.IsType<RadialGradientBrush>(PaintBrush.Across(PaintBrush.From("radial-gradient(#000, #fff)"), box));
        Assert.Equal(new Point(60, 45), radial.Center);
        Assert.True(radial.IsFrozen);
    }
}
