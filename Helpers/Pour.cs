namespace Aquila.Helpers;

/// <summary>
/// A picture painted in a colour (docs/cores-e-formas, phase 2c): each pixel takes the paint at its lightness, as a share
/// of the picture's lightest, and keeps its own transparency. An icon of one colour — black, white or any — so takes the
/// paint whole; one of two colours keeps its second tone, darker; a photo comes out in shades of the paint, never a block
/// of it. Pure, on Pbgra32 bytes (premultiplied, blue first), so it is tested without drawing anything.
/// </summary>
public static class Pour
{
    /// <summary>Writes the painted picture over <paramref name="paint"/>, which holds the paint as it falls on each
    /// pixel — a gradient's colours included. Both arrays are the same size, four bytes a pixel.</summary>
    public static void Into(byte[] picture, byte[] paint)
    {
        // The lightest of the most opaque pixels — an icon's body, never its soft edge, whose colour premultiplying
        // rounded: a near-black edge read as a light grey would make the body only part of the paint.
        byte most = 0;
        for (var i = 3; i < picture.Length; i += 4) most = Math.Max(most, picture[i]);
        var lightest = 0.0;
        for (var i = 0; i < picture.Length; i += 4)
            if (picture[i + 3] == most) lightest = Math.Max(lightest, Lightness(picture, i));

        for (var i = 0; i < picture.Length; i += 4)
        {
            var alpha = picture[i + 3];

            // Nothing lighter than black: every pixel is the shape, the paint all of it.
            var share = lightest <= 0 || alpha == 0 ? 1 : Math.Min(1, Lightness(picture, i) / lightest);
            for (var c = 0; c < 3; c++) paint[i + c] = (byte)Math.Round(paint[i + c] * share * alpha / 255);
            paint[i + 3] = (byte)Math.Round(paint[i + 3] * alpha / 255.0);
        }
    }

    // How light a pixel is, 0 to 1, from its colour without its transparency: premultiplied bytes over its alpha.
    private static double Lightness(byte[] p, int i) =>
        p[i + 3] == 0 ? 0 : (0.0722 * p[i] + 0.7152 * p[i + 1] + 0.2126 * p[i + 2]) / p[i + 3];
}
