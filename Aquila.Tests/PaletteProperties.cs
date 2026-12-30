using Aquila.Models;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// The colours the editor offers and the space they are worked out in (docs/cores-e-formas, phase 4). The palette's
/// promise is that a row looks equally light and that a companion differs by its hue alone, so that is what is asked.
/// </summary>
public sealed class PaletteProperties
{
    private static Arbitrary<Rgba> Colours() =>
        Gen.Choose(0, 0xFFFFFF).Select(n => new Rgba((byte)(n >> 16), (byte)(n >> 8), (byte)n, 255)).ToArbitrary();

    // Neither a grey nor so light or dark that a screen has no colour to give its companions.
    private static Arbitrary<Rgba> Lively() =>
        Colours().Filter(c => Oklch.From(c) is { Lightness: > 0.3 and < 0.85, Vividness: > 0.3 });

    /// <summary>The sliders are read from a colour and write one: opening the window must not move it a shade.</summary>
    [Property(MaxTest = 5000)]
    public Property A_colour_comes_back_as_it_was() =>
        Prop.ForAll(Colours(), colour => Oklch.From(colour).ToRgba() == colour);

    /// <summary>However vivid it is asked to be, a colour keeps its hue and its lightness, and is one a screen has. Written
    /// in bytes it reads back a little short of the most: by a seventh in the deepest blues, which have few steps.</summary>
    [Property(MaxTest = 1000)]
    public Property More_vivid_than_a_screen_shows_is_the_most_it_shows() =>
        Prop.ForAll(Lively(), colour =>
        {
            var asked = Oklch.From(colour) with { Chroma = 1 };
            var given = Oklch.From(asked.ToRgba());
            return Math.Abs(given.Lightness - asked.Lightness) < 0.01 && Apart(given.Hue, asked.Hue) < 3 && given.Vividness > 0.8;
        });

    [Property(MaxTest = 1000)]
    public Property What_goes_with_a_colour_is_as_light_and_stands_where_it_should() =>
        Prop.ForAll(Lively(), colour =>
        {
            var c = Oklch.From(colour);
            return Palette.GoesWith(colour).Select(Oklch.From).Zip([30, 30, 120, 180, 120])
                .All(at => Math.Abs(at.First.Lightness - c.Lightness) < 0.01 && Math.Abs(Apart(at.First.Hue, c.Hue) - at.Second) < 6);
        });

    /// <summary>Every row of the board is as light all along, and the rows go from light to dark — the greys' too, which
    /// have a scale of their own, from white to black.</summary>
    [Fact]
    public void The_board_has_rows_of_one_lightness()
    {
        var rows = Palette.Base.Select(Oklch.From).Chunk(13).ToList();

        Assert.Equal(8, rows.Count);
        Assert.Equal(104, Palette.Base.Distinct().Count());
        Assert.All(rows, row => Assert.True(row[..12].Max(c => c.Lightness) - row[..12].Min(c => c.Lightness) < 0.01));
        Assert.All(Enumerable.Range(0, 13), column => Assert.True(
            rows.Zip(rows.Skip(1)).All(pair => pair.First[column].Lightness > pair.Second[column].Lightness)));
        Assert.Equal((new Rgba(255, 255, 255, 255), new Rgba(0, 0, 0, 255)), (Palette.Base[12], Palette.Base[^1]));
    }

    [Property(MaxTest = 500)]
    public Property A_colours_tones_go_from_light_to_dark() =>
        Prop.ForAll(Colours(), colour =>
        {
            var tones = Palette.TonesOf(colour).Select(t => Oklch.From(t).Lightness).ToList();
            return tones.Count == 8 && tones.Zip(tones.Skip(1)).All(pair => pair.First > pair.Second);
        });

    /// <summary>Lines are told apart by their colour, so each one added differs from every one there is, the four a chart
    /// takes most of all. Found by it: beside a brown that was nearly grey, every line came out nearly grey.</summary>
    [Property(MaxTest = 300)]
    public Property A_line_more_is_told_from_every_one_there_is() =>
        Prop.ForAll(Lively(), first =>
        {
            var used = new List<Rgba> { first };
            while (used.Count < 8)
            {
                var next = Palette.Next(used);
                var nearest = used.Min(u => Oklch.From(next).DistanceTo(Oklch.From(u)));
                if (nearest < (used.Count < 4 ? 0.08 : 0.04)) return false;
                used.Add(next);
            }

            return true;
        });

    /// <summary>A first line with no hue still gives the next one a colour.</summary>
    [Theory]
    [InlineData(255), InlineData(128), InlineData(0)]
    public void After_a_grey_line_comes_a_coloured_one(byte light) =>
        Assert.True(Oklch.From(Palette.Next([new Rgba(light, light, light, 255)])).Chroma > 0.08);

    [Theory]
    [InlineData("#F5A623", "amber")]
    [InlineData("#FF6B35", "orange")]
    [InlineData("#8ECDFF", "light blue")]
    [InlineData("#FFFF00", "yellow")]
    [InlineData("#0C746B", "deep teal")]
    [InlineData("#2E3B4E", "dark blue grey")]
    [InlineData("#808080", "grey")]
    [InlineData("#000000", "black")]
    [InlineData("#FFFFFF", "white")]
    public void Colours_are_called_what_people_call_them(string hex, string name) =>
        Assert.Equal(name, Palette.Name(Paint.Read(hex)!.Stops[0].Colour));

    private static double Apart(double a, double b) => Math.Abs(Oklch.Turned(a - b + 180) - 180);
}
