using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Aquila.DesktopSurface;

/// <summary>
/// A window of pages (docs/paginas-passo-2, phase 3): a normal window — in the taskbar, moved, sized, maximized and
/// closed like any other, behind whatever is clicked — with the app's Mica and title bar, whose content is a
/// surface's widgets. What the card dashboard will become.
///
/// Sized to its widgets until the user sizes it: WPF itself turns <see cref="Window.SizeToContent"/> off the moment a
/// border is dragged, and that is when it becomes a fixed size. <see cref="Fit"/> goes back. Fitted, widgets may be
/// dragged as far as a screen, and the window follows them; fixed or maximized, they are held inside it. Maximized,
/// it is never sized to its content, whatever was chosen: WPF put a fitted window back to maximized from minimized
/// at the size of its widgets, in the maximized window's corner (João, 2026-12-03, entering edit mode).
///
/// Built in code like the screen's window. The kit dresses only <c>Application.MainWindow</c> at a theme change, so
/// this one dresses itself — it may stay open for days, through Windows switching at sunset.
///
/// Frameless (docs/paginas-passo-3), it is what the dashboard window was: no title bar and no border — its edges still
/// size it, unseen — out of the taskbar, and dragged by anywhere outside edit mode. With no minimize box, since nothing
/// would bring it back: Minimize All passes over it, as it does while editing.
/// </summary>
internal sealed class PageWindow : FluentWindow, ISurfaceWindow
{
    /// <summary>Room between the window's edge and a widget at nought.</summary>
    private const double Inset = 12;

    private readonly TitleBar _bar;
    private bool _closedByUser;
    private bool _fits;
    private bool _frameless;
    private bool _editing;
    private bool _sizing;   // while SizeToContent is set here, not by a border dragged

    /// <summary>How it stood when last not minimized — what it goes back to.</summary>
    private WindowState _shownAs;

    public WidgetCanvas Widgets { get; } = new();

    public string Label { get; }

    public string Key { get; }

    /// <summary>Sized to its widgets, rather than by the user — whenever it stands normally.</summary>
    public bool Fits => _fits;

    /// <summary>Maximized, or minimized from maximized.</summary>
    public bool Maximized => (WindowState == WindowState.Minimized ? _shownAs : WindowState) == WindowState.Maximized;

    /// <summary>Raised when the window was moved, sized, maximized, restored or fitted.</summary>
    public event Action? Placed;

    /// <summary>Raised when the user closed it — with the title bar's button, Alt+F4 or the taskbar — and not when the
    /// app did: WPF closes every window on the way out, and a window shut that way is open at the next start.</summary>
    public event Action? ClosedByUser;

    public PageWindow(string key, string label, Rect? at, bool fits, bool maximized, bool frameless)
    {
        Key = key;
        Label = label;
        Title = label;

        // The kit's floor is 460 and wins without a word (CLAUDE.md); an empty window still has room to drop into.
        MinWidth = 320;
        MinHeight = 200;
        ExtendsContentIntoTitleBar = true;
        WindowBackdropType = WindowBackdropType.Mica;
        WindowCornerPreference = WindowCornerPreference.Round;
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        _bar = new TitleBar { Title = label };
        _bar.CloseClicked += (_, _) => _closedByUser = true;

        // A background, so a press on an empty spot reaches the window, to be dragged by while frameless.
        var root = new DockPanel { Background = System.Windows.Media.Brushes.Transparent };
        DockPanel.SetDock(_bar, Dock.Top);
        root.Children.Add(_bar);
        root.Children.Add(new Border { Padding = new Thickness(Inset), Child = Widgets });
        Content = root;

        if (at is { } place && OnSomeScreen(place))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top) = (place.X, place.Y);
            if (!fits && place.Width > 0 && place.Height > 0) (Width, Height) = (place.Width, place.Height);
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        _fits = fits;
        SetFrameless(frameless);
        if (maximized) WindowState = WindowState.Maximized;
        _shownAs = WindowState;
        SizeToWidgets();

        Widgets.SizeChanged += (_, _) => Hold();
        LocationChanged += (_, _) => Placed?.Invoke();
        SizeChanged += (_, _) => Placed?.Invoke();
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized) _shownAs = WindowState;
            SizeToWidgets();
            Placed?.Invoke();
        };
        ApplicationThemeManager.Changed += OnThemeChanged;
    }

    /// <summary>Sized to the widgets again, from now on.</summary>
    public void Fit()
    {
        _fits = true;
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        SizeToWidgets();
        Placed?.Invoke();
    }

    /// <summary>Sized to the content while fitted and standing normally, and never otherwise.</summary>
    private void SizeToWidgets()
    {
        _sizing = true;
        SizeToContent = _fits && WindowState == WindowState.Normal ? SizeToContent.WidthAndHeight : SizeToContent.Manual;
        _sizing = false;
        Hold();
    }

    /// <summary>
    /// Into the middle of its screen's working area, once it has taken the size of what it now holds: a window opens
    /// empty, in the middle, and grows from its corner when the starter page fills it. In device pixels, so a screen's
    /// scaling cannot put it off centre. Left as it is while maximized or sized by hand: its user placed it.
    /// </summary>
    public void Centre() => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
    {
        if (WindowState != WindowState.Normal || !_fits
            || PresentationSource.FromVisual(this) is not { CompositionTarget: { } target })
            return;

        var size = target.TransformToDevice.Transform(new Vector(ActualWidth, ActualHeight));
        var hwnd = new WindowInteropHelper(this).Handle;
        var work = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero,
            work.Left + (int)Math.Max(0, (work.Width - size.X) / 2), work.Top + (int)Math.Max(0, (work.Height - size.Y) / 2),
            0, 0, NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
    });

    /// <summary>In front and up — out of the taskbar too, if it was minimized, which activating alone does not undo.
    /// </summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = _shownAs;
        Activate();
    }

    /// <summary>What the title bar and the taskbar say — the page on show.</summary>
    public void Retitle(string text) => Title = _bar.Title = text;

    /// <summary>
    /// Edit mode on its widgets, which are what is being edited — so the window stays up. Entering edit mode clears
    /// the screen with the shell's Minimize All, which passes over a window with no minimize box; while editing, this
    /// one has none, so it is never swept, and the shell's undo on the way out has nothing of ours to restore. Swept
    /// and put back by hand, that undo turned a maximized window normal (measured, 2026-12-04). Called before the
    /// sweep. A window minimized beforehand comes back up.
    /// </summary>
    public void SetEditing(bool editing)
    {
        _editing = editing;
        Widgets.SetEditing(editing);
        Restyle();
        if (editing && WindowState == WindowState.Minimized) WindowState = _shownAs;
    }

    /// <summary>With or without its title bar, border and taskbar button.</summary>
    public void SetFrameless(bool frameless)
    {
        _frameless = frameless;
        _bar.Visibility = frameless ? Visibility.Collapsed : Visibility.Visible;
        ShowInTaskbar = !frameless;
        if (frameless && WindowState == WindowState.Minimized) WindowState = _shownAs;
        Restyle();
    }

    /// <summary>The minimize box while neither editing nor frameless, and Windows' border unless frameless — both the
    /// window handle's, so nothing until it has one.</summary>
    private void Restyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlStyle).ToInt64();
        style = _editing || _frameless ? style & ~NativeMethods.WsMinimizeBox : style | NativeMethods.WsMinimizeBox;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GwlStyle, new IntPtr(style));

        var border = _frameless ? NativeMethods.DwmColorNone : NativeMethods.DwmColorDefault;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DwmwaBorderColor, ref border, sizeof(int));
    }

    /// <summary>Frameless, a press anywhere the widgets do not take moves the window, as the title bar would.</summary>
    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_frameless && !_editing && !e.Handled && e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
            DragMove();
    }

    public System.Drawing.Rectangle Area
    {
        get
        {
            if (PresentationSource.FromVisual(Widgets) is null) return System.Drawing.Rectangle.Empty;
            var from = Widgets.PointToScreen(new Point(0, 0));
            var to = Widgets.PointToScreen(new Point(Widgets.ActualWidth, Widgets.ActualHeight));
            return System.Drawing.Rectangle.FromLTRB((int)from.X, (int)from.Y, (int)to.X, (int)to.Y);
        }
    }

    /// <summary>Where the window stands when it is not maximized, in DIPs.</summary>
    public Rect Place => WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;

    /// <summary>Where widgets are held: as far as a screen while the window follows them, else inside it.</summary>
    private void Hold() => Widgets.Limit = _fits && WindowState == WindowState.Normal
        ? SystemParameters.WorkArea.Size
        : new Size(Widgets.ActualWidth, Widgets.ActualHeight);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != SizeToContentProperty || _sizing) return;

        // Not set here, so WPF's: a border dragged.
        if (SizeToContent == SizeToContent.Manual && WindowState == WindowState.Normal) _fits = false;
        Hold();
        Placed?.Invoke();
    }

    private void OnThemeChanged(ApplicationTheme theme, System.Windows.Media.Color accent) =>
        WindowBackgroundManager.UpdateBackground(this, theme, WindowBackdropType.Mica);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnMessage);
        Restyle();
    }

    /// <summary>Alt+F4 and the taskbar's Close ask through the system menu's command; the app's own close does not.
    /// </summary>
    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int SystemCommand = 0x0112, CloseCommand = 0xF060;
        if (message == SystemCommand && (wParam.ToInt64() & 0xFFF0) == CloseCommand) _closedByUser = true;
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        ApplicationThemeManager.Changed -= OnThemeChanged;
        base.OnClosed(e);
        if (_closedByUser) ClosedByUser?.Invoke();
    }

    /// <summary>A place remembered from a screen that is no longer here would open the window out of sight.</summary>
    private static bool OnSomeScreen(Rect place) =>
        double.IsFinite(place.X) && double.IsFinite(place.Y)
        && new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)
            .IntersectsWith(new Rect(place.X, place.Y, Math.Max(place.Width, 100), Math.Max(place.Height, 100)));
}
