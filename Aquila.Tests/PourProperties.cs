using Aquila.Helpers;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// A picture painted at its lightness (docs/cores-e-formas, phase 2c). Pixels are Pbgra32 — premultiplied, so a colour
/// byte is never above its alpha — and every picture and paint here is made that way, as WPF hands them over.
/// </summary>
public sealed class PourProperties
{
    // One pixel, premultiplied: blue, green, red, alpha.
    private static byte[] Pixel(byte r, byte g, byte b, byte a) =>
        [(byte)Math.Round(b * a / 255.0), (byte)Math.Round(g * a / 255.0), (byte)Math.Round(r * a / 255.0), a];

    private static Gen<byte[]> Pixels(Gen<byte[]> pixel) =>
        from count in Gen.Choose(1, 40)
        from pixels in pixel.ArrayOf(count)
        select pixels.SelectMany(p => p).ToArray();

    private static readonly Gen<byte> Byte = Gen.Choose(0, 255).Select(n => (byte)n);

    private static readonly Gen<byte[]> AnyPixel =
        from r in Byte from g in Byte from b in Byte from a in Byte select Pixel(r, g, b, a);

    /// <summary>Whatever the picture and the paint, what comes out is a picture WPF can hold — no colour above its
    /// alpha — no brighter than the paint, and exactly as transparent as the picture and the paint together.</summary>
    [Property(MaxTest = 500)]
    public Property The_paint_keeps_the_picture_s_transparency() =>
        Prop.ForAll((from picture in Pixels(AnyPixel) from paint in AnyPixel.ArrayOf(picture.Length / 4)
                     select (picture, paint: paint.SelectMany(p => p).ToArray())).ToArbitrary(), test =>
        {
            var output = (byte[])test.paint.Clone();
            Pour.Into(test.picture, output);
            for (var i = 0; i < output.Length; i += 4)
            {
                if (Math.Abs(output[i + 3] - test.paint[i + 3] * test.picture[i + 3] / 255.0) > 0.5) return false;
                for (var c = 0; c < 3; c++)
                    if (output[i + c] > output[i + 3] || output[i + c] > test.paint[i + c]) return false;
            }
            return true;
        });

    /// <summary>An icon of one colour — black, white or any, with its soft edges — takes the paint whole wherever it is
    /// all there, and never more than the paint at its edges (the transparency property says it).</summary>
    [Property(MaxTest = 300)]
    public Property An_icon_of_one_colour_takes_the_paint_whole() =>
        Prop.ForAll((from r in Byte from g in Byte from b in Byte
                     from alphas in Byte.ArrayOf(20)
                     from paint in AnyPixel
                     select (icon: alphas.Append((byte)255).SelectMany(a => Pixel(r, g, b, a)).ToArray(), paint)).ToArbitrary(), test =>
        {
            var paint = Enumerable.Repeat(test.paint, test.icon.Length / 4).SelectMany(p => p).ToArray();
            Pour.Into(test.icon, paint);
            for (var i = 0; i < paint.Length; i += 4)
                if (test.icon[i + 3] == 255)
                    for (var c = 0; c < 4; c++)
                        if (Math.Abs(paint[i + c] - test.paint[c] * test.icon[i + 3] / 255.0) > 2) return false;
            return true;
        });

    [Fact]
    public void A_second_colour_keeps_its_tone_darker()
    {
        // White and a mid grey, painted orange: the white is the orange, the grey half of it.
        byte[] picture = [.. Pixel(255, 255, 255, 255), .. Pixel(128, 128, 128, 255), .. Pixel(0, 0, 0, 0)];
        byte[] paint = [.. Pixel(255, 90, 31, 255), .. Pixel(255, 90, 31, 255), .. Pixel(255, 90, 31, 255)];
        Pour.Into(picture, paint);

        Assert.Equal(Pixel(255, 90, 31, 255), paint[..4]);
        Assert.Equal(Pixel(128, 45, 16, 255), paint[4..8]);
        Assert.Equal([0, 0, 0, 0], paint[8..]);
    }
}
