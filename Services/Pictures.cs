using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Aquila.Models;

namespace Aquila.Services;

/// <summary>
/// The pictures in <c>Documents\Aquila\assets</c>, named by file: which names are allowed, bringing a chosen file in,
/// reading one at the size it is drawn, and laying it over a colour; the drawings a Shape shows (SVG) live there too.
/// Every rule about a picture's name lives here, because the name comes from a page file — which someone else may have
/// written — and must never reach outside the folder.
/// </summary>
public static class Pictures
{
    /// <summary>What a name must end in: a Backdrop's or a Picture's pictures, and a Shape's drawings.</summary>
    public static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".svg"];

    /// <summary>A bare file name with a picture's extension: no folder, no drive, no stream, no device — so it can only
    /// name a file inside assets.</summary>
    public static bool IsName(string name) =>
        name.Length > 0
        && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !AquilaPaths.IsDevice(name)
        && Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    public static string PathOf(string name) => Path.Combine(AquilaPaths.Assets, name);

    /// <summary>The name itself if it is free, else the first of "name 2", "name 3"… that is.</summary>
    public static string FreeName(string wanted, Func<string, bool> taken)
    {
        if (!taken(wanted)) return wanted;

        var stem = Path.GetFileNameWithoutExtension(wanted);
        var extension = Path.GetExtension(wanted);
        for (var n = 2; ; n++)
        {
            var name = $"{stem} {n}{extension}";
            if (!taken(name)) return name;
        }
    }

    /// <summary>
    /// Brings a chosen file into assets and gives its name: as it is when it is there already, or when the file of
    /// that name there holds the same bytes; otherwise copied under the first free name, never over another picture.
    /// </summary>
    public static string Bring(string source)
    {
        Directory.CreateDirectory(AquilaPaths.Assets);
        var full = Path.GetFullPath(source);
        var name = Path.GetFileName(full);

        if (string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(AquilaPaths.Assets),
                StringComparison.OrdinalIgnoreCase))
            return name;

        return Bring(name, File.ReadAllBytes(full));
    }

    /// <summary>A picture's bytes into assets under its name, by the same rule — kept as it is when the file of that
    /// name holds the same bytes, otherwise written under the first free name. How a pack's pictures arrive.</summary>
    public static string Bring(string name, byte[] bytes)
    {
        Directory.CreateDirectory(AquilaPaths.Assets);
        if (File.Exists(PathOf(name)) && File.ReadAllBytes(PathOf(name)).AsSpan().SequenceEqual(bytes))
            return name;

        name = FreeName(name, n => File.Exists(PathOf(n)));
        File.WriteAllBytes(PathOf(name), bytes);
        return name;
    }

    /// <summary>Where a picture of <paramref name="picture"/>'s shape is drawn in <paramref name="box"/>: covering it
    /// (cut at the long sides), whole inside it, or pulled to its shape — centred, in the box's units.</summary>
    public static Rect Place(Size picture, Size box, ImageFit fit)
    {
        if (fit == ImageFit.Stretch || picture.Width <= 0 || picture.Height <= 0) return new Rect(box);

        var across = box.Width / picture.Width;
        var down = box.Height / picture.Height;
        var scale = fit == ImageFit.Fill ? Math.Max(across, down) : Math.Min(across, down);
        var size = new Size(picture.Width * scale, picture.Height * scale);
        return new Rect(new Point((box.Width - size.Width) / 2, (box.Height - size.Height) / 2), size);
    }

    /// <summary>How many pixels wide a picture must be read to look sharp drawn in <paramref name="box"/>: as many as
    /// it covers on screen, never more than the file has. A 4K photo read whole is 33 MB.</summary>
    public static int WidthFor(Size original, Size box, ImageFit fit, double dpi)
    {
        var drawn = Place(original, box, fit);
        var scale = Math.Min(1, Math.Max(drawn.Width * dpi / original.Width, drawn.Height * dpi / original.Height));
        return Math.Max(1, (int)Math.Ceiling(original.Width * scale));
    }

    /// <summary>A picture as read: its name, the file's own size in pixels, and the picture, perhaps read smaller.
    /// </summary>
    public sealed record Read(string Name, Size Original, BitmapSource Picture);

    /// <summary>
    /// Reads a picture <paramref name="width"/>(its own size) pixels wide — or null when the name is not allowed, or the
    /// file is gone or is not a picture. Read whole and let go of, so the file is never held open; frozen.
    /// </summary>
    public static Read? Load(string name, Func<Size, int> width)
    {
        if (!IsName(name)) return null;

        try
        {
            var bytes = File.ReadAllBytes(PathOf(name));
            var header = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None).Frames[0];
            var original = new Size(header.PixelWidth, header.PixelHeight);

            var picture = new BitmapImage();
            picture.BeginInit();
            picture.StreamSource = new MemoryStream(bytes);
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.DecodePixelWidth = width(original);
            picture.EndInit();
            picture.Freeze();
            return new Read(name, original, picture);
        }
        catch (Exception)
        {
            // Gone, unreadable or not a picture: a Backdrop without its picture is still a Backdrop.
            return null;
        }
    }

    /// <summary>A drawing in assets, read for its shapes (<see cref="Svg"/>) — or null when the name is not allowed or
    /// not an SVG's, or the file is gone, too long or not a drawing.</summary>
    public static SvgDrawing? Drawing(string name)
    {
        if (!IsName(name) || !Path.GetExtension(name).Equals(".svg", StringComparison.OrdinalIgnoreCase)) return null;

        try
        {
            var file = new FileInfo(PathOf(name));
            return file.Length <= 2L * Svg.Longest ? Svg.Read(File.ReadAllText(file.FullName)) : null;
        }
        catch (Exception)
        {
            // Gone or unreadable: a Shape without its drawing draws nothing, as a Backdrop without its picture does.
            return null;
        }
    }

    /// <summary>
    /// The colour with the picture over it, as one brush for a border's background — which WPF already draws inside
    /// the outline and its rounded corners, so the picture is cut to the box and nothing more.
    /// </summary>
    public static Brush Over(Brush colour, BitmapSource picture, Size box, ImageFit fit, double opacity)
    {
        var area = new Rect(box);
        var layer = new DrawingGroup { Opacity = Math.Clamp(opacity, 0, 1), ClipGeometry = new RectangleGeometry(area) };
        layer.Children.Add(new ImageDrawing(picture, Place(new Size(picture.PixelWidth, picture.PixelHeight), box, fit)));

        var both = new DrawingGroup();
        both.Children.Add(new GeometryDrawing(colour, null, new RectangleGeometry(area)));
        both.Children.Add(layer);

        var brush = new DrawingBrush(both)
        {
            Stretch = Stretch.Fill,
            Viewbox = area,
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }
}
