using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Aquila.DesktopSurface;

/// <summary>
/// A dashed box drawn on a screen's canvas in edit mode: round the widgets chosen together, or the rectangle being
/// drawn to choose them (filled faintly then, as a file explorer draws it). Drawn, never hit, so a press on what is
/// under it still reaches it.
/// </summary>
internal sealed class BoxAdorner : Adorner
{
    private readonly Pen _pen;
    private readonly Brush? _fill;
    private Rect _box = Rect.Empty;

    public BoxAdorner(UIElement canvas, Brush accent, bool filled) : base(canvas)
    {
        _pen = new Pen(accent, 1) { DashStyle = DashStyles.Dash };
        _pen.Freeze();

        if (filled)
        {
            _fill = accent.Clone();
            _fill.Opacity = 0.12;
            _fill.Freeze();
        }
    }

    /// <summary>Where the box is, in the canvas's coordinates.</summary>
    public Rect Box
    {
        get => _box;
        set
        {
            if (_box == value) return;
            _box = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (!_box.IsEmpty) drawingContext.DrawRoundedRectangle(_fill, _pen, _box, 4, 4);
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;
}
