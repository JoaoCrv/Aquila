using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Aquila.Controls.Primitives;
using Aquila.Helpers;

namespace Aquila.Controls;

/// <summary>
/// The panel a desktop widget sits in: a Border that can glow, and that can be drawn once and kept. The glow is drawn
/// outside the widget's box and takes none of its room, so a widget keeps its size and its place when it is given one.
/// In black it is a soft shadow, which is what the editor's colour window has of it.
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

    /// <summary>
    /// Drawn once and kept, for a panel with a photo on it: whatever moves over a panel has it drawn again at every frame,
    /// and a photo over a whole page was nearly half of what that page cost (measured 2026-12-30). Read back pixel for
    /// pixel, which is what makes it cheap, so it looks the same.
    /// </summary>
    public bool Kept
    {
        get => CacheMode is not null;
        set
        {
            if (value == Kept) return;
            CacheMode = value ? new BitmapCache(Enlarged(VisualTreeHelper.GetDpi(this))) { SnapsToDevicePixels = true } : null;
            RenderOptions.SetBitmapScalingMode(this, value ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Unspecified);
        }
    }

    // WPF keeps it at the primary screen's scale, whichever screen it is on.
    private static readonly double Primary = VisualTreeHelper.GetDpi(new DrawingVisual()).DpiScaleX;
    private static double Enlarged(DpiScale screen) => screen.DpiScaleX / Primary;

    protected override void OnDpiChanged(DpiScale before, DpiScale now)
    {
        base.OnDpiChanged(before, now);
        if (CacheMode is BitmapCache kept) kept.RenderAtScale = Enlarged(now);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (GlowSize > 0 && Glow is { } glow)
        {
            // WPF centres an outline on the corner radius, so the panel's own corner is half a stroke rounder. The glow
            // reaches whole pixels out, or a kept panel, which counts from the glow's edge, would fall between them.
            var box = new Rect(RenderSize);
            var radius = CornerRadius.TopLeft > 0 ? CornerRadius.TopLeft + BorderThickness.Left / 2 : 0;
            var pixel = 1 / VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Draw.Glow(drawing, box, radius, Math.Round(GlowSize / pixel) * pixel, PaintBrush.Across(glow, box), pixel);
        }

        base.OnRender(drawing);
    }

    // A press on the glow is a press on what lies under it, not on the widget.
    protected override HitTestResult? HitTestCore(PointHitTestParameters at) =>
        new Rect(RenderSize).Contains(at.HitPoint) ? base.HitTestCore(at) : null;
}
