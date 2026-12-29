using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Aquila.Helpers;
using Aquila.Models;
using Aquila.Services;

namespace Aquila.Controls;

/// <summary>The colour a Picture is painted in when it is told to be: the preset's value colour.</summary>
public interface IPictureStyle
{
    Brush? Paint { get; set; }
}

/// <summary>What a Picture shows and how — the widget's, since it is what is on screen.</summary>
public interface IPictureForm
{
    BitmapSource? Picture { get; set; }
    ImageFit Fit { get; set; }
    double PictureOpacity { get; set; }
    bool Painted { get; set; }
}

/// <summary>
/// A Picture (docs/cores-e-formas, phase 2c): a PNG or JPG alone — no panel — placed in its box as a Backdrop's picture
/// is, and cut at it. In its own colours, or painted (<see cref="Pour"/>): the paint at each pixel's lightness, its
/// transparency kept — an icon of one colour takes the paint whole, a photo comes out in its shades — with a gradient
/// laid across the whole picture. Turned with the widget's angle as every figure is. With no picture to show, a faint
/// dashed outline, so one just made can be found.
/// </summary>
public sealed class PictureTile : FrameworkElement, IPictureStyle, IPictureForm, ITurnedFigure
{
    private BitmapSource? _picture;
    private ImageFit _fit = ImageFit.Fit;
    private double _opacity = 1;
    private bool _painted;
    private Brush? _paint;
    private double _angle;

    // The picture painted, made when it is next drawn after the picture, the paint or the choice changes.
    private BitmapSource? _poured;

    public PictureTile() => SizeChanged += (_, _) => FigureScaling.Turn(this, _angle);

    public BitmapSource? Picture { get => _picture; set { _picture = value; Repaint(); } }
    public ImageFit Fit { get => _fit; set { _fit = value; InvalidateVisual(); } }
    public double PictureOpacity { get => _opacity; set { _opacity = value; InvalidateVisual(); } }
    public bool Painted { get => _painted; set { _painted = value; Repaint(); } }
    public Brush? Paint { get => _paint; set { _paint = value; Repaint(); } }
    public double Angle { get => _angle; set { _angle = value; FigureScaling.Turn(this, value); } }

    protected override void OnRender(DrawingContext dc)
    {
        var box = new Rect(0, 0, ActualWidth, ActualHeight);
        if (box.Width <= 0 || box.Height <= 0) return;

        if (_picture is null)
        {
            dc.PushOpacity(0.4);
            dc.DrawRectangle(null, new Pen(_paint ?? Brushes.Gray, 1) { DashStyle = DashStyles.Dash },
                new Rect(0.5, 0.5, Math.Max(0, box.Width - 1), Math.Max(0, box.Height - 1)));
            dc.Pop();
            return;
        }

        var place = Pictures.Place(new Size(_picture.PixelWidth, _picture.PixelHeight), box.Size, _fit);
        dc.PushClip(new RectangleGeometry(box));
        dc.PushOpacity(Math.Clamp(_opacity, 0, 1));
        dc.DrawImage(_painted && _paint is not null ? _poured ??= Poured(_picture, _paint) : _picture, place);
        dc.Pop();
        dc.Pop();
    }

    private void Repaint()
    {
        _poured = null;
        InvalidateVisual();
    }

    // The paint laid over the picture's pixels, a gradient across all of them, and poured into it.
    private static BitmapSource Poured(BitmapSource picture, Brush paint)
    {
        var source = picture.Format == PixelFormats.Pbgra32
            ? picture
            : new FormatConvertedBitmap(picture, PixelFormats.Pbgra32, null, 0);
        var (width, height) = (source.PixelWidth, source.PixelHeight);
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(paint, null, new Rect(0, 0, width, height));
        var layer = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        layer.Render(visual);
        var colours = new byte[pixels.Length];
        layer.CopyPixels(colours, width * 4, 0);

        Pour.Into(pixels, colours);
        var poured = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, colours, width * 4);
        poured.Freeze();
        return poured;
    }
}
