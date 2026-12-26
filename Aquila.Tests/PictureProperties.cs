using System.IO;
using System.Windows;
using Aquila.Models;
using Aquila.Services;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Xunit;

namespace Aquila.Tests;

/// <summary>
/// A Backdrop's picture (<see cref="Pictures"/>): the name a page gives it, the name a copy takes, and where it is drawn.
/// The name comes from a page file, which someone else may have written, so the first rule is that no name accepted can
/// reach outside the assets folder.
/// </summary>
public sealed class PictureProperties
{
    /// <summary>Names built from plain words and from the ways a path might try to leave: up, rooted, a drive, a share, a
    /// stream, a device.</summary>
    private static Gen<string> Names() =>
        Gen.Elements("photo", "a b", "..", ".", "", "C:", "C:\\", "\\\\server\\share\\", "..\\", "../", "dir/", ":stream",
                "CON", " ", "é")
            .ArrayOf()
            .SelectMany(parts => Gen.Elements(".png", ".jpg", ".JPEG", ".svg", ".gif", "", ".png.exe", ".svg.exe", ".png ", ".png:x")
                .Select(extension => string.Concat(parts) + extension));

    [Property(MaxTest = 1000)]
    public Property No_name_accepted_reaches_outside_assets() =>
        Prop.ForAll(Names().ToArbitrary(), name =>
        {
            if (!Pictures.IsName(name)) return true;
            var assets = Path.GetFullPath(AquilaPaths.Assets) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(Pictures.PathOf(name)).StartsWith(assets, StringComparison.OrdinalIgnoreCase);
        });

    [Theory]
    [InlineData("photo.png")]
    [InlineData("a b.JPG")]
    [InlineData("x.jpeg")]
    [InlineData("logo.SVG")]
    public void A_plain_picture_name_is_accepted(string name) => Assert.True(Pictures.IsName(name));

    [Theory]
    [InlineData("")]
    [InlineData("..\\x.png")]
    [InlineData("../x.png")]
    [InlineData("dir/x.png")]
    [InlineData("C:\\x.png")]
    [InlineData("C:x.png")]
    [InlineData("\\\\server\\share\\x.png")]
    [InlineData("x.png:stream")]
    [InlineData("x.gif")]
    [InlineData("x.png.exe")]
    [InlineData("nul.png")]
    [InlineData("COM1.jpg")]
    [InlineData("con.old.png")]
    [InlineData("lpt³ .png")]
    public void A_path_or_another_kind_of_file_is_not(string name) => Assert.False(Pictures.IsName(name));

    /// <summary>A picture brought in keeps its name when it is free, and otherwise takes one no other picture has.</summary>
    [Property(MaxTest = 300)]
    public Property A_copy_never_takes_a_name_in_use() =>
        Prop.ForAll(Gen.Choose(1, 6).Select(n => n == 1 ? "photo.png" : $"Photo {n}.png").ArrayOf().ToArbitrary(), taken =>
        {
            var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = Pictures.FreeName("photo.png", used.Contains);
            return !used.Contains(name) && (used.Contains("photo.png") || name == "photo.png") && name.EndsWith(".png");
        });

    [Fact]
    public void A_name_in_use_is_numbered_on() =>
        Assert.Equal("photo 3.png", Pictures.FreeName("photo.png", name => name is "photo.png" or "photo 2.png"));

    private static Gen<Size> Sizes(int most) =>
        Gen.Choose(1, most).Two().Select(pair => new Size(pair.Item1, pair.Item2));

    /// <summary>Fill covers the box and Fit stays inside it, both keeping the picture's shape and centred; Stretch is the
    /// box.</summary>
    [Property(MaxTest = 500)]
    public Property A_picture_is_placed_as_its_fit_says() =>
        Prop.ForAll(Sizes(5000).ToArbitrary(), Sizes(2000).ToArbitrary(), Gen.Elements(Enum.GetValues<ImageFit>()).ToArbitrary(),
            (picture, box, fit) =>
            {
                var at = Pictures.Place(picture, box, fit);
                const double near = 1e-6;
                if (fit == ImageFit.Stretch) return at == new Rect(box);

                var shape = Math.Abs(at.Width / at.Height - picture.Width / picture.Height) < near * picture.Width / picture.Height + near;
                var centred = Math.Abs(at.X + at.Width / 2 - box.Width / 2) < near && Math.Abs(at.Y + at.Height / 2 - box.Height / 2) < near;
                var edges = fit == ImageFit.Fill
                    ? at.Left <= near && at.Top <= near && at.Right >= box.Width - near && at.Bottom >= box.Height - near
                    : at.Left >= -near && at.Top >= -near && at.Right <= box.Width + near && at.Bottom <= box.Height + near;
                return shape && centred && edges;
            });

    /// <summary>A picture is never read wider than its file, nor narrower than a pixel.</summary>
    [Property(MaxTest = 300)]
    public Property A_picture_is_never_read_larger_than_it_is() =>
        Prop.ForAll(Sizes(5000).ToArbitrary(), Sizes(2000).ToArbitrary(), Gen.Elements(1.0, 1.25, 1.5, 2.0).ToArbitrary(),
            (picture, box, dpi) =>
                Enum.GetValues<ImageFit>().All(fit => Pictures.WidthFor(picture, box, fit, dpi) is var width
                                                     && width >= 1 && width <= picture.Width));

    /// <summary>A picture's name and how it is drawn survive a save, and a widget written before pictures has none.
    /// </summary>
    [Fact]
    public void A_picture_survives_a_save()
    {
        var page = new WidgetPage
        {
            Widgets = [new DesktopWidgetDefinition
            {
                Kind = DesktopWidgetKind.Backdrop, Image = "card.png", ImageFit = ImageFit.Fit, ImageOpacity = 0.4,
            }],
        };
        var again = Assert.Single(DesktopLayoutService.ParsePage(DesktopLayoutService.WritePage(page)).Widgets);
        Assert.Equal(("card.png", ImageFit.Fit, 0.4), (again.Image, again.ImageFit, again.ImageOpacity));

        var (old, _) = DesktopLayoutService.Parse("""[ { "Kind": "Backdrop", "X": 3 } ]""");
        var plain = Assert.Single(old);
        Assert.Equal(("", ImageFit.Fill, 1.0), (plain.Image, plain.ImageFit, plain.ImageOpacity));
    }
}
