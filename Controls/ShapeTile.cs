using System.Windows;
using System.Windows.Media;
using Aquila.Models;

namespace Aquila.Controls;

/// <summary>A piece painted as a shape: its outline, its fill and how thick the outline is — the preset's
/// (<see cref="PresetShape"/>), at the widget's scale.</summary>
public interface IShapeStyle
{
    Brush? Stroke { get; set; }
    Brush? Fill { get; set; }
    double Thickness { get; set; }
}

/// <summary>What a shape draws — the widget's, since it is what is on screen.</summary>
public interface IShapeForm
{
    ShapeForm Form { get; set; }
}

/// <summary>
/// A Shape (docs/cores-e-formas, phase 2): a line along the longer side of its box, through the middle, or an ellipse
/// filling it — each inside the box with its outline, so nothing pokes out of the widget. Drawn in one pass, no
/// elements of its own. Turned with the widget's angle as every figure is: a picture turned in its frame.
/// </summary>
public sealed class ShapeTile : FrameworkElement, IShapeStyle, IShapeForm, ITurnedFigure
{
    private ShapeForm _form;
    private Brush? _stroke;
    private Brush? _fill;
    private double _thickness = 2;
    private double _angle;

    public ShapeTile() => SizeChanged += (_, _) => FigureScaling.Turn(this, _angle);

    public ShapeForm Form { get => _form; set { _form = value; InvalidateVisual(); } }
    public Brush? Stroke { get => _stroke; set { _stroke = value; InvalidateVisual(); } }
    public Brush? Fill { get => _fill; set { _fill = value; InvalidateVisual(); } }
    public double Thickness { get => _thickness; set { _thickness = value; InvalidateVisual(); } }
    public double Angle { get => _angle; set { _angle = value; FigureScaling.Turn(this, value); } }

    protected override void OnRender(DrawingContext dc)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        if (w <= 0 || h <= 0) return;

        var t = double.IsFinite(_thickness) ? Math.Max(0, _thickness) : 0;
        var pen = t > 0 && _stroke is not null
            ? new Pen(_stroke, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }
            : null;

        if (_form == ShapeForm.Ellipse)
        {
            dc.DrawEllipse(_fill, pen, new Point(w / 2, h / 2), Math.Max(0, (w - t) / 2), Math.Max(0, (h - t) / 2));
            return;
        }

        // Its round ends inside the box: half the thickness in from each end. A line standing up is the line lying down,
        // turned a quarter — so a gradient runs along it either way, as it does along a line the widget turns.
        if (pen is null) return;
        var standing = h > w;
        var length = standing ? h : w;
        if (standing) dc.PushTransform(new RotateTransform(90, w / 2, h / 2));
        dc.DrawLine(pen, new Point(w / 2 - length / 2 + t / 2, h / 2), new Point(w / 2 + Math.Max(0, length / 2 - t / 2), h / 2));
        if (standing) dc.Pop();
    }
}
