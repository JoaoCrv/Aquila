using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Aquila.Controls.Primitives;
using Aquila.Helpers;

namespace Aquila.Controls;

/// <summary>
/// The panel a desktop widget sits in: a Border that can glow. The glow is drawn outside the widget's box and takes none
/// of its room, so a widget keeps its size and its place when it is given one.
/// </summary>
public sealed class WidgetPanel : Border
{
    public static readonly DependencyProperty GlowProperty = DependencyProperty.Register(nameof(Glow), typeof(Brush),
        typeof(WidgetPanel), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What it glows in. A gradient lies across the panel, as the outline's does.</summary>
    public Brush? Glow
    {
        get => (Brush?)GetValue(GlowProperty);
        set => SetValue(GlowProperty, value);
    }

    // The canvas arranges again too: its window is fitted to what the widgets draw.
    public static readonly DependencyProperty GlowSizeProperty = DependencyProperty.Register(nameof(GlowSize), typeof(double),
        typeof(WidgetPanel), new FrameworkPropertyMetadata(0d,
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsParentArrange));

    /// <summary>How far past the panel it reaches. None at nought.</summary>
    public double GlowSize
    {
        get => (double)GetValue(GlowSizeProperty);
        set => SetValue(GlowSizeProperty, value);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (GlowSize > 0 && Glow is { } glow)
        {
            // WPF centres an outline on the corner radius, so the panel's own corner is half a stroke rounder.
            var box = new Rect(RenderSize);
            var radius = CornerRadius.TopLeft > 0 ? CornerRadius.TopLeft + BorderThickness.Left / 2 : 0;
            Draw.Glow(drawing, box, radius, GlowSize, PaintBrush.Across(glow, box),
                1 / VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        base.OnRender(drawing);
    }

    // A press on the glow is a press on what lies under it, not on the widget.
    protected override HitTestResult? HitTestCore(PointHitTestParameters at) =>
        new Rect(RenderSize).Contains(at.HitPoint) ? base.HitTestCore(at) : null;
}
