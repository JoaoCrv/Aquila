using System.Windows;
using System.Windows.Media;
using Aquila.Helpers;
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

    /// <summary>The drawing it shows as <see cref="ShapeForm.Drawing"/>, with the name of the file it was read from:
    /// kept together so a re-dress, which comes at every step of a drag, need not read the file again.</summary>
    (string File, SvgDrawing? Drawing) Drawing { get; set; }
}

/// <summary>
/// A Shape (docs/cores-e-formas, phase 2): a line along the longer side of its box, through the middle, an ellipse
/// filling it — each inside the box with its outline, so nothing pokes out of the widget — or a drawing read from an
/// SVG, whole inside the box. Drawn in one pass, no elements of its own. Turned with the widget's angle as every
/// figure is: a picture turned in its frame.
/// </summary>
public sealed class ShapeTile : FrameworkElement, IShapeStyle, IShapeForm, ITurnedFigure
{
    private ShapeForm _form;
    private Brush? _stroke;
    private Brush? _fill;
    private double _thickness = 2;
    private double _angle;
    private (string File, SvgDrawing? Drawing) _drawing = ("", null);
    private List<Part> _parts = [];
    private Rect _frame = Rect.Empty;

    // One of a drawing's shapes, made once when the drawing arrives: its geometry where the SVG puts it, whether it is
    // filled, and its stroke — the width already scaled by the element's own transform, 0 for none.
    private sealed record Part(Geometry Geometry, bool Filled, double Stroke, SvgCap Cap, SvgJoin Join);

    public ShapeTile() => SizeChanged += (_, _) => FigureScaling.Turn(this, _angle);

    public ShapeForm Form { get => _form; set { _form = value; InvalidateVisual(); } }
    public Brush? Stroke { get => _stroke; set { _stroke = value; InvalidateVisual(); } }
    public Brush? Fill { get => _fill; set { _fill = value; InvalidateVisual(); } }
    public double Thickness { get => _thickness; set { _thickness = value; InvalidateVisual(); } }
    public double Angle { get => _angle; set { _angle = value; FigureScaling.Turn(this, value); } }

    public (string File, SvgDrawing? Drawing) Drawing
    {
        get => _drawing;
        set { _drawing = value; (_parts, _frame) = Parts(value.Drawing); InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (w, h) = (ActualWidth, ActualHeight);
        if (w <= 0 || h <= 0) return;

        var t = double.IsFinite(_thickness) ? Math.Max(0, _thickness) : 0;
        var pen = t > 0 && _stroke is not null
            ? new Pen(_stroke, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }
            : null;

        if (_form == ShapeForm.Drawing)
        {
            Draw(dc, w, h);
            return;
        }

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

    // The drawing whole inside the box, centred, in the preset's colours — each laid across the whole drawing, so a
    // gradient does not start again in every shape. The SVG says where there is fill and stroke, and how thick. What
    // lies off its page (Inkscape keeps swatches there) is cut at the box, as SVG cuts it at its own.
    private void Draw(DrawingContext dc, double w, double h)
    {
        if (_parts.Count == 0 || _frame.IsEmpty) return;

        var scale = Math.Min(_frame.Width > 0 ? w / _frame.Width : double.MaxValue,
            _frame.Height > 0 ? h / _frame.Height : double.MaxValue);
        if (scale is <= 0 or double.MaxValue) return;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            (w - _frame.Width * scale) / 2 - _frame.X * scale, (h - _frame.Height * scale) / 2 - _frame.Y * scale));
        var fill = _fill is null ? null : PaintBrush.Across(_fill, _frame);
        var stroke = _stroke is null ? null : PaintBrush.Across(_stroke, _frame);
        foreach (var part in _parts)
        {
            var pen = part.Stroke > 0 && stroke is not null
                ? new Pen(stroke, part.Stroke)
                {
                    StartLineCap = Cap(part.Cap),
                    EndLineCap = Cap(part.Cap),
                    LineJoin = part.Join switch { SvgJoin.Round => PenLineJoin.Round, SvgJoin.Bevel => PenLineJoin.Bevel, _ => PenLineJoin.Miter },
                    MiterLimit = 4,
                }
                : null;
            dc.DrawGeometry(part.Filled ? fill : null, pen, part.Geometry);
        }
        dc.Pop();
        dc.Pop();
    }

    private static PenLineCap Cap(SvgCap cap) =>
        cap switch { SvgCap.Round => PenLineCap.Round, SvgCap.Square => PenLineCap.Square, _ => PenLineCap.Flat };

    // A drawing's shapes as geometry, and the box it is fitted by: its viewBox, else its shapes' own bounds.
    private static (List<Part>, Rect) Parts(SvgDrawing? drawing)
    {
        var parts = new List<Part>();
        var bounds = Rect.Empty;
        foreach (var shape in drawing?.Shapes ?? [])
        {
            Geometry geometry;
            try
            {
                geometry = Geometry.Parse((shape.EvenOdd ? "F0 " : "F1 ") + shape.Data);
            }
            catch (Exception)
            {
                continue;
            }

            if (geometry.IsFrozen) geometry = geometry.Clone();
            var m = shape.Matrix;
            geometry.Transform = new MatrixTransform(m.A, m.B, m.C, m.D, m.E, m.F);
            geometry.Freeze();

            var box = geometry.Bounds;
            if (box.IsEmpty || !double.IsFinite(box.Width) || !double.IsFinite(box.Height)) continue;

            var stroke = shape.Stroked ? shape.StrokeWidth * m.Scale : 0;
            box.Inflate(stroke / 2, stroke / 2);
            bounds.Union(box);
            parts.Add(new Part(geometry, shape.Filled, stroke, shape.Cap, shape.Join));
        }

        return (parts, drawing?.Frame is { } f ? new Rect(f.X, f.Y, f.Width, f.Height) : bounds);
    }
}
