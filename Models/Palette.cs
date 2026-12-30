namespace Aquila.Models;

/// <summary>
/// The colours the editor offers (docs/cores-e-formas, phase 4): a set to start from, the tones of any colour, the ones
/// that go with it, and what to call each. All worked out in <see cref="Oklch"/>, so every colour of a row is as light
/// as the next.
/// </summary>
public static class Palette
{
    // Twelve hues round the wheel, red to pink. Dark is how far each has turned by its darkest tone: a yellow that only
    // loses light goes the green of old mustard, and turned towards red it is a brown.
    private static readonly (double Hue, double Dark)[] Hues =
        [(18, 9), (60, -22), (96, -44), (120, 10), (152, 0), (180, 8), (208, 18), (238, 12), (266, 6), (294, -4), (324, -2), (352, 16)];

    private static readonly (string Name, double Hue)[] Names =
    [
        ("red", 22), ("orange", 48), ("amber", 74), ("yellow", 98), ("lime", 122), ("green", 150), ("teal", 180),
        ("cyan", 208), ("blue", 246), ("indigo", 272), ("violet", 296), ("fuchsia", 324), ("pink", 354),
    ];

    // The tones, light to dark: how light each is and how vivid, which is most in the middle.
    private static readonly (double Lightness, double Chroma)[] Tones =
        [(0.945, 0.05), (0.885, 0.10), (0.81, 0.15), (0.725, 0.185), (0.625, 0.205), (0.505, 0.18), (0.365, 0.125), (0.225, 0.05)];

    // The greys have a scale of their own, from white to black.
    private static readonly double[] Greys = [1, 0.92, 0.82, 0.70, 0.56, 0.42, 0.28, 0];

    /// <summary>The set to start from, a row for each tone: the twelve hues, then a grey.</summary>
    public static IReadOnlyList<Rgba> Base { get; } =
    [
        .. Tones.SelectMany((_, row) => Hues.Select(h => Tone(row, h.Hue, 1)).Append(new Oklch(Greys[row], 0, 0).ToRgba())),
    ];

    /// <summary>A colour's own tones, light to dark, as vivid or as quiet as it is.</summary>
    public static IEnumerable<Rgba> TonesOf(Rgba colour)
    {
        var c = Oklch.From(colour);
        return Tones.Select((_, row) => Tone(row, c.Hue, c.Vividness));
    }

    /// <summary>The colours that go with this one, by where they stand on the wheel: its two neighbours, the other two
    /// corners of its triangle, and its opposite. As light as it is and as vivid as a screen can show them.</summary>
    public static IEnumerable<Rgba> GoesWith(Rgba colour)
    {
        var c = Oklch.From(colour);
        return new[] { -30, 30, 120, 180, 240 }
            .Select(turn => new Oklch(Math.Min(c.Lightness, Lightest), c.Chroma, c.Hue + turn).ToRgba());
    }

    /// <summary>A colour for one more line beside the ones there are: round the wheel from the first, the one that looks
    /// least like any of them. Lines are told apart by their colour, so it always has some, whatever the first has.</summary>
    public static Rgba Next(IReadOnlyList<Rgba> used)
    {
        var seen = used.Select(Oklch.From).ToList();
        var first = seen[0];
        // A grey has no place on the wheel to start from, so it is given blue's.
        var hue = first.Vividness < Grey ? 246 : first.Hue;
        return Enumerable.Range(0, 12)
            .Select(i => new Oklch(Math.Clamp(first.Lightness, 0.5, Lightest), Math.Max(first.Chroma, 0.1), hue + 30 * i).ToRgba())
            .MaxBy(offered => seen.Min(Oklch.From(offered).DistanceTo));
    }

    // Past this only a yellow has any colour left to show: a companion would come out white.
    private const double Lightest = 0.85;

    /// <summary>What to call a colour: "Deep teal" says at once what "#0C746B" does not, and is all a screen reader has
    /// to go by.</summary>
    public static string Name(Rgba colour)
    {
        var c = Oklch.From(colour);
        if (c.Lightness < 0.13) return "black";
        if (c.Lightness > 0.985) return "white";

        var tone = c.Lightness switch
        {
            // A strong yellow or lime is a light colour, and nobody says so.
            > 0.77 when c.Chroma > 0.15 => "",
            > 0.92 => "pale ",
            > 0.77 => "light ",
            > 0.55 => "",
            > 0.43 => "deep ",
            > 0.29 => "dark ",
            _ => "very dark ",
        };
        var hue = Names.MinBy(n => Apart(n.Hue, c.Hue)).Name;
        return tone + (c.Vividness < Grey ? "grey" : c is { Vividness: < 0.35, Chroma: < 0.045 } ? $"{hue} grey" : hue);
    }

    // As vivid as this or less, a colour reads as a grey and its hue as an accident of rounding.
    private const double Grey = 0.1;

    private static Rgba Tone(int row, double hue, double vividness)
    {
        var (lightness, chroma) = Tones[row];
        // Yellow is itself only while it is light, and it takes more colour than the rest to be it.
        if (lightness > 0.6) chroma *= 1 + 0.9 * Math.Max(0, 1 - Apart(hue, 95) / 45);

        var dark = (Tones[0].Lightness - lightness) / (Tones[0].Lightness - Tones[^1].Lightness);
        hue += Hues.MinBy(h => Apart(h.Hue, hue)).Dark * dark;
        return new Oklch(lightness, Math.Min(chroma, 0.97 * Oklch.Most(lightness, hue)) * vividness, hue).ToRgba();
    }

    /// <summary>How far apart two hues stand on the wheel, the short way round: 0 to 180.</summary>
    private static double Apart(double a, double b) => Math.Abs(Oklch.Turned(a - b + 180) - 180);
}
