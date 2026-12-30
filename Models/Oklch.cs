namespace Aquila.Models;

/// <summary>
/// A colour as the eye orders it: how light it is, 0 to 1, how vivid, and which hue, in degrees (docs/cores-e-formas,
/// phase 4). It is OKLab, by Björn Ottosson (2020), read as an angle and a distance from grey.
///
/// Its worth is that equal steps look equal. Turn the hue and the colour stays as light and as vivid as it was, which
/// the usual hue bar never managed: its yellow is twice as light as its blue. So a palette can have rows that
/// match, and a colour can be given others that go with it by its hue alone.
/// </summary>
public readonly record struct Oklch(double Lightness, double Chroma, double Hue)
{
    public static Oklch From(Rgba colour)
    {
        double r = Linear(colour.R), g = Linear(colour.G), b = Linear(colour.B);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);

        var x = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var y = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        return new Oklch(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            Math.Sqrt(x * x + y * y), Turned(Math.Atan2(y, x) * 180 / Math.PI));
    }

    /// <summary>The colour on a screen. More vivid than a screen shows at this lightness and hue, it is the most vivid
    /// one there is: the hue and the lightness are what it was asked for.</summary>
    public Rgba ToRgba()
    {
        var (r, g, b) = (Shows(Lightness, Chroma, Hue) ? this : this with { Chroma = Most(Lightness, Hue) }).Light();
        return new Rgba(Byte(r), Byte(g), Byte(b), 255);
    }

    /// <summary>The most vivid a screen shows at a lightness and a hue, found by halving: the edge of what a screen has
    /// is a crooked shape, and twenty halvings place it far closer than a byte can tell.</summary>
    public static double Most(double lightness, double hue)
    {
        double shown = 0, tooMuch = 0.4;
        for (var i = 0; i < 20; i++)
        {
            var half = (shown + tooMuch) / 2;
            if (Shows(lightness, half, hue)) shown = half;
            else tooMuch = half;
        }

        return shown;
    }

    /// <summary>How much of the colour a screen could show at this lightness and hue it has: 0 for a grey, 1 for the most
    /// vivid there is.</summary>
    public double Vividness => Most(Lightness, Hue) is var most && most < 0.001 ? 0 : Math.Min(1, Chroma / most);

    /// <summary>How different two colours look.</summary>
    public double DistanceTo(Oklch other)
    {
        // The hue's share of it: the chord between the two on the wheel, nothing for a grey.
        var chord = 2 * Math.Sqrt(Chroma * other.Chroma) * Math.Sin((Hue - other.Hue) * Math.PI / 360);
        var (light, vivid) = (Lightness - other.Lightness, Chroma - other.Chroma);
        return Math.Sqrt(light * light + vivid * vivid + chord * chord);
    }

    /// <summary>A hue brought into 0 to 360.</summary>
    public static double Turned(double degrees) => (degrees % 360 + 360) % 360;

    // Red, green and blue as light, each 0 to 1 when a screen can show the colour and past either end when it cannot.
    private (double R, double G, double B) Light()
    {
        var (y, x) = Math.SinCos(Hue * Math.PI / 180);
        (x, y) = (x * Chroma, y * Chroma);

        var l = Cube(Lightness + 0.3963377774 * x + 0.2158037573 * y);
        var m = Cube(Lightness - 0.1055613458 * x - 0.0638541728 * y);
        var s = Cube(Lightness - 0.0894841775 * x - 1.2914855480 * y);
        return (4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    // A hair of room, so a colour a screen does show is not turned away for the last digit of its arithmetic.
    private static bool Shows(double lightness, double chroma, double hue)
    {
        var (r, g, b) = new Oklch(lightness, chroma, hue).Light();
        return Math.Min(r, Math.Min(g, b)) >= -0.000001 && Math.Max(r, Math.Max(g, b)) <= 1.000001;
    }

    private static double Cube(double n) => n * n * n;

    // What a byte of a colour stands for in light, and back: sRGB's own curve.
    private static double Linear(byte part)
    {
        var c = part / 255d;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte Byte(double light)
    {
        var c = Math.Clamp(light, 0, 1);
        return (byte)Math.Round(255 * (c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055));
    }
}
