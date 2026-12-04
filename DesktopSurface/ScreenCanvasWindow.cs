using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static Aquila.DesktopSurface.NativeMethods;

namespace Aquila.DesktopSurface;

/// <summary>
/// The per-monitor "screen canvas" window that will host the dynamic background (layer 0) and the
/// widgets (layer 1, on <see cref="Surface"/>). Built in code (not XAML) so the whole
/// <see cref="Aquila.DesktopSurface"/> folder stays self-contained and domain-free — ready to extract later.
///
/// Styles were brought up one at a time and each verified on screen (2026-07): per-screen positioning →
/// borderless → transparency → no taskbar entry → click-through. (An earlier "everything at once" version
/// looked broken, but that turned out to be a disabled setting, not the styles.)
///
/// The window covers the screen only while editing. Otherwise it covers what its widgets cover, and a screen with
/// none has no window up at all (#50): a transparent window is kept as a bitmap of its whole size, four bytes a
/// pixel, almost all of them clear. Canvas coordinates stay the SCREEN's — the content is shifted, not moved — so
/// nothing outside this class knows the window changed size.
///
/// What happens to the widgets on it — choosing, dragging, resizing — is <see cref="WidgetCanvas"/>'s, shared with
/// the page windows.
/// </summary>
internal sealed class ScreenCanvasWindow : Window, ISurfaceWindow
{
    private readonly System.Drawing.Rectangle _deviceBounds;
    private readonly bool _clickThrough;

    private bool _editing;
    private readonly TranslateTransform _shift = new();
    private Rect _screen = Rect.Empty; // the whole screen, in DIPs
    private double _dipsPerPixel = 1;

    /// <summary>Room left around the widgets, so nothing drawn at an edge is cut by the window's.</summary>
    private const double FitMargin = 8;

    public WidgetCanvas Widgets { get; } = new();

    /// <summary>Layer 1: where widget controls get added (as plain WPF children).</summary>
    public System.Windows.Controls.Canvas Surface => Widgets.Surface;

    /// <summary>The screen this canvas covers, in physical pixels.</summary>
    public System.Drawing.Rectangle Area => _deviceBounds;

    public string Label { get; }

    /// <summary>Stable monitor identity for saved layouts — see <see cref="ScreenIdentity"/>.</summary>
    public string Key { get; }

    public ScreenCanvasWindow(System.Drawing.Rectangle deviceBounds, string screenLabel, string screenKey,
        bool clickThrough)
    {
        _deviceBounds = deviceBounds;
        Label = screenLabel;
        Key = screenKey;
        _clickThrough = clickThrough;
        Title = "Aquila Desktop Surface";

        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false; // Fit shows it again whenever a widget arrives, and must never take the focus

        Content = Widgets;

        Surface.RenderTransform = _shift;
        // Not from inside the canvas's arrange: resizing the window there would lay it out again mid-pass.
        Widgets.ExtentChanged += () => Dispatcher.BeginInvoke(Fit);
    }

    /// <summary>
    /// Enters/leaves edit mode (#30). Canvas level: click-through is lifted so widgets can be
    /// grabbed, and each one gets a dashed outline. Widget level (the dragging) is plain WPF —
    /// no Win32 at all. Always driven from the app, never from the widget itself, which is why there's no
    /// in-surface affordance to turn it on.
    /// </summary>
    public void SetEditing(bool editing)
    {
        if (_editing == editing) return;
        _editing = editing;

        // Only the click-through bit is touched. WS_EX_NOACTIVATE stays on: mouse messages arrive without
        // it, so dragging works while the surface still never steals focus.
        if (_clickThrough) SetClickThrough(!editing);

        Widgets.SetEditing(editing);
        Fit();
    }

    /// <summary>The whole screen while editing, so a widget can be dragged anywhere on it or sent to an empty one;
    /// otherwise the widgets' extent, and nothing on screen when there are none.</summary>
    private void Fit()
    {
        if (_screen.IsEmpty) return; // before OnSourceInitialized, which calls it again

        var area = _editing ? new Rect(_screen.Size) : Around(Widgets.Extent);
        if (area.IsEmpty)
        {
            if (IsVisible) Hide();
            return;
        }

        _shift.X = -area.X;
        _shift.Y = -area.Y;
        Left = _screen.X + area.X;
        Top = _screen.Y + area.Y;
        Width = area.Width;
        Height = area.Height;
        if (!IsVisible) Show();
    }

    /// <summary>The extent with its margin, inside the screen, and on whole device pixels: a window at a fraction
    /// of one would draw every widget in it a fraction off, and blurred.</summary>
    private Rect Around(Rect extent)
    {
        if (extent.IsEmpty) return extent;

        extent.Inflate(FitMargin, FitMargin);
        extent.Intersect(new Rect(_screen.Size));
        if (extent.IsEmpty) return extent;

        var d = _dipsPerPixel;
        return new Rect(
            new Point(Math.Floor(extent.Left / d) * d, Math.Floor(extent.Top / d) * d),
            new Point(Math.Ceiling(extent.Right / d) * d, Math.Ceiling(extent.Bottom / d) * d));
    }

    private void SetClickThrough(bool enabled)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle = enabled ? exStyle | WsExTransparent : exStyle & ~WsExTransparent;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Cover the whole target screen. Screen.Bounds is physical pixels; convert to the DIPs WPF's
        // Left/Top/Width/Height expect using this window's DPI. Mixed-DPI multi-monitor is a known
        // follow-up (#24) — correct for the common uniform-DPI case.
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            var fromDevice = source.CompositionTarget.TransformFromDevice;
            var topLeft = fromDevice.Transform(new Point(_deviceBounds.Left, _deviceBounds.Top));
            var bottomRight = fromDevice.Transform(new Point(_deviceBounds.Right, _deviceBounds.Bottom));
            Left = topLeft.X;
            Top = topLeft.Y;
            Width = bottomRight.X - topLeft.X;
            Height = bottomRight.Y - topLeft.Y;
            _screen = new Rect(topLeft, bottomRight);
            _dipsPerPixel = fromDevice.M11;
            Widgets.Limit = _screen.Size;
        }

        if (_clickThrough) SetClickThrough(true);

        // After whoever showed it has put its widgets on (the surface service populates right after Show): a canvas
        // that stays empty never re-arranges to a different extent, so nothing else would ever take it down.
        Dispatcher.BeginInvoke(Fit, System.Windows.Threading.DispatcherPriority.Background);
    }
}
